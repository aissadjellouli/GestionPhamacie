using Pharma.Application.Caisse;
using Pharma.Application.Commun;
using Pharma.Application.Personnel;
using Pharma.Domain.Caisse;
using Pharma.Domain.Commun;
using Pharma.Domain.Personnel;

namespace Pharma.Application.Tests;

/// <summary>Personnel en mémoire : un membre fictif, avances et versements gardés pour le contrôle.</summary>
internal sealed class PersonnelEnMemoire : IPersonnel
{
    public MembrePersonnel Membre { get; set; } = new(7, "Membre fictif", "Vendeur", null, null, 30000, null, null, true, 0, 0, null, false);
    public decimal? Pourcentage { get; set; }
    public List<AvanceAEcrire> Avances { get; } = [];
    public List<VersementAEcrire> Versements { get; } = [];
    public List<AnnulationPersonnel> AnnulationsAvance { get; } = [];
    public List<AnnulationPersonnel> AnnulationsVersement { get; } = [];
    public AvancePersonnel? Avance { get; set; }
    public VersementPersonnel? Versement { get; set; }

    public Task<decimal?> PlafondPourcentageAsync(CancellationToken ct = default) => Task.FromResult(Pourcentage);
    public Task ModifierPlafondPourcentageAsync(decimal? p, long u, CancellationToken ct = default) { Pourcentage = p; return Task.CompletedTask; }
    public Task<IReadOnlyList<MembrePersonnel>> MembresAsync(DateOnly mois, bool inactifs, CancellationToken ct = default) =>
        Task.FromResult<IReadOnlyList<MembrePersonnel>>([Membre]);
    public Task<FichePersonnel?> FicheAsync(long id, DateOnly mois, CancellationToken ct = default) =>
        Task.FromResult(id == Membre.Id ? new FichePersonnel(Membre with { PlafondDuMois = RegleAvancePersonnel.Plafond(Membre.SalaireNet, Membre.PlafondAvance, Pourcentage) }, [], []) : null);
    public Task<IReadOnlyList<CompteSansFiche>> ComptesSansFicheAsync(CancellationToken ct = default) => Task.FromResult<IReadOnlyList<CompteSansFiche>>([]);
    public List<MembreAEcrire> MembresEcrits { get; } = [];
    public Task<long> EnregistrerMembreAsync(MembreAEcrire m, long u, CancellationToken ct = default) { MembresEcrits.Add(m); return Task.FromResult(m.Id ?? 8L); }
    public Task<long> AvancerAsync(AvanceAEcrire a, CancellationToken ct = default) { Avances.Add(a); return Task.FromResult(20L); }
    public Task<(long Id, VersementCalcule Calcul)> VerserAsync(VersementAEcrire v, CancellationToken ct = default)
    {
        Versements.Add(v);
        return Task.FromResult((30L, RegleAvancePersonnel.Calculer(v.Salaire, Membre.AvancesNonRetenues)));
    }
    public Task<AvancePersonnel?> AvanceAsync(long id, CancellationToken ct = default) => Task.FromResult(Avance);
    public Task<VersementPersonnel?> VersementAsync(long id, CancellationToken ct = default) => Task.FromResult(Versement);
    public Task AnnulerAvanceAsync(AnnulationPersonnel a, CancellationToken ct = default) { AnnulationsAvance.Add(a); return Task.CompletedTask; }
    public Task AnnulerVersementAsync(AnnulationPersonnel a, CancellationToken ct = default) { AnnulationsVersement.Add(a); return Task.CompletedTask; }
    public Task<EtatMensuelPersonnel> EtatMensuelAsync(DateOnly mois, CancellationToken ct = default) =>
        Task.FromResult(new EtatMensuelPersonnel(mois, "Pharmacie fictive", []));
    public Task<RecuAvancePersonnel?> RecuAvanceAsync(long id, CancellationToken ct = default) => Task.FromResult<RecuAvancePersonnel?>(null);
}

public class PersonnelTests
{
    private static readonly HorlogeFixe Horloge = new(new DateOnly(2026, 12, 17));
    private static DroitsFactices Titulaire => new("tresorerie.gerer", "caisse.cloturer", "caisse.voir_ecart") { Titulaire = true };
    private static DroitsFactices Employe => new("tresorerie.gerer", "caisse.cloturer", "caisse.ouvrir_tiroir");

    private static AvancerPersonnel Avancer(PersonnelEnMemoire p, DroitsFactices? droits = null, SessionsEnMemoire? sessions = null, JournalEspion? j = null) =>
        new(p, droits ?? Titulaire, Horloge, j ?? new JournalEspion(), sessions ?? new SessionsEnMemoire { Especes = 20000 }, new TresorerieEnMemoire());

    private static VerserSalairePersonnel Verser(PersonnelEnMemoire p, DroitsFactices? droits = null, SessionsEnMemoire? sessions = null) =>
        new(p, droits ?? Titulaire, Horloge, new JournalEspion(), sessions ?? new SessionsEnMemoire { Especes = 50000 }, new TresorerieEnMemoire());

    [Fact]
    public async Task Tout_est_reserve_au_titulaire()
    {
        var p = new PersonnelEnMemoire();
        await Assert.ThrowsAsync<DroitRefuseException>(() => new ConsulterPersonnel(p, Employe, Horloge, new TresorerieEnMemoire()).MembresAsync(1, null, false));
        await Assert.ThrowsAsync<DroitRefuseException>(() => Avancer(p, Employe).ExecuterAsync(7, 1000, "tiroir", null, null, 1, "Caisse 1"));
        await Assert.ThrowsAsync<DroitRefuseException>(() => Verser(p, Employe).ExecuterAsync(7, null, null, "tiroir", null, null, 1, "Caisse 1"));
        await Assert.ThrowsAsync<DroitRefuseException>(() =>
            new EnregistrerMembrePersonnel(p, Employe, new JournalEspion()).ExecuterAsync(null, "X", null, null, 1000, null, null, true, 1));
        await Assert.ThrowsAsync<DroitRefuseException>(() => new ModifierPlafondPersonnel(p, Employe, new JournalEspion()).ExecuterAsync(50, 1));
        await Assert.ThrowsAsync<DroitRefuseException>(() =>
            new AnnulerPersonnel(p, Employe, Horloge, new JournalEspion(), new SessionsEnMemoire()).AvanceAsync(20, "Erreur de saisie", 1, "Caisse 1"));
        Assert.Empty(p.Avances);
        Assert.Empty(p.Versements);
        Assert.Empty(p.MembresEcrits);
    }

    [Fact]
    public async Task Avance_du_tiroir_de_la_caisse_ouverte_du_poste_et_journalisee()
    {
        var p = new PersonnelEnMemoire();
        var j = new JournalEspion();
        var sessions = new SessionsEnMemoire { Especes = 20000 };
        sessions.Parametres = sessions.Parametres with { SeuilSortieTiroir = 5000 };
        await Avancer(p, sessions: sessions, j: j).ExecuterAsync(7, 3000, "tiroir", null, "  pour le loyer  ", 1, "Caisse 1");
        var a = Assert.Single(p.Avances);
        Assert.Equal((RegleAvancePersonnel.SourceTiroir, 1L, "Caisse 1", (long?)null, "pour le loyer"), (a.Source, a.SessionId!.Value, a.Poste, a.CompteId, a.Note));
        Assert.Equal(Horloge.Aujourdhui, a.Date);
        Assert.Null(a.ValidePar);   // sous le seuil de validation des sorties du tiroir
        Assert.Contains("personnel_avance", j.Actions);
        // Au-delà du seuil : le titulaire valide lui-même la sortie (valideur noté sur le bon)
        await Avancer(p, sessions: sessions).ExecuterAsync(7, 6000, "tiroir", null, null, 1, "Caisse 1");
        Assert.Equal(1L, p.Avances[1].ValidePar);
    }

    [Fact]
    public async Task Avance_du_tiroir_refusee_sans_caisse_ouverte_ou_au_dela_des_especes()
    {
        var p = new PersonnelEnMemoire();
        var e = await Assert.ThrowsAsync<RegleMetierException>(() => Avancer(p).ExecuterAsync(7, 1000, "tiroir", null, null, 1, "Autre poste"));
        Assert.Equal("source", e.Champ);
        await Assert.ThrowsAsync<RegleMetierException>(() => Avancer(p, sessions: new SessionsEnMemoire { Especes = 0 }).ExecuterAsync(7, 9000, "tiroir", null, null, 1, "Caisse 1"));
        Assert.Empty(p.Avances);
    }

    [Fact]
    public async Task Avance_de_la_tresorerie_compte_actif_et_solde_suffisant()
    {
        var p = new PersonnelEnMemoire();
        Assert.Equal("compte", (await Assert.ThrowsAsync<RegleMetierException>(() => Avancer(p).ExecuterAsync(7, 1000, "tresorerie", null, null, 1, null))).Champ);
        Assert.Equal("montant", (await Assert.ThrowsAsync<RegleMetierException>(() => Avancer(p).ExecuterAsync(7, 20000, "tresorerie", 1, null, 1, null))).Champ);
        await Avancer(p).ExecuterAsync(7, 20000, "tresorerie", 2, null, 1, null);
        var a = Assert.Single(p.Avances);
        Assert.Equal((RegleAvancePersonnel.SourceTresorerie, 2L, (long?)null), (a.Source, a.CompteId!.Value, a.SessionId));
    }

    [Fact]
    public async Task Plafond_du_mois_et_membre_inactif()
    {
        var p = new PersonnelEnMemoire { Pourcentage = 50 };
        p.Membre = p.Membre with { AvancesDuMois = 14000 };
        var e = await Assert.ThrowsAsync<RegleMetierException>(() => Avancer(p).ExecuterAsync(7, 2000, "tiroir", null, null, 1, "Caisse 1"));
        Assert.Equal("montant", e.Champ);
        await Avancer(p).ExecuterAsync(7, 1000, "tiroir", null, null, 1, "Caisse 1");
        Assert.Equal(15000m, Assert.Single(p.Avances).Plafond);   // revérifié sous verrou par la base
        p.Membre = p.Membre with { Actif = false, AvancesDuMois = 0 };
        Assert.Equal("membre", (await Assert.ThrowsAsync<RegleMetierException>(() => Avancer(p).ExecuterAsync(7, 100, "tiroir", null, null, 1, "Caisse 1"))).Champ);
    }

    [Fact]
    public async Task Salaire_verse_moins_les_avances_le_reste_reporte()
    {
        var p = new PersonnelEnMemoire();
        p.Membre = p.Membre with { AvancesNonRetenues = 8000 };
        var apercu = await Verser(p).ApercuAsync(7, null, 1);
        Assert.Equal(new VersementCalcule(30000, 8000, 22000, 0), apercu);
        var (_, calcul) = await Verser(p).ExecuterAsync(7, null, 32000, "tresorerie", 2, "prime", 1, null);
        Assert.Equal(new VersementCalcule(32000, 8000, 24000, 0), calcul);
        Assert.Equal(new DateOnly(2026, 12, 1), Assert.Single(p.Versements).Mois);

        // Avances au-delà du salaire : rien n'est versé, aucune source exigée, le reste passe au mois suivant
        var q = new PersonnelEnMemoire();
        q.Membre = q.Membre with { AvancesNonRetenues = 42000 };
        var (_, tout) = await Verser(q).ExecuterAsync(7, null, null, null, null, null, 1, null);
        Assert.Equal(new VersementCalcule(30000, 30000, 0, 12000), tout);
        Assert.Null(Assert.Single(q.Versements).Source);
    }

    [Fact]
    public async Task Salaire_deja_verse_ou_mois_a_venir_refuse()
    {
        var p = new PersonnelEnMemoire();
        p.Membre = p.Membre with { MoisVerse = true };
        Assert.Equal("mois", (await Assert.ThrowsAsync<RegleMetierException>(() => Verser(p).ExecuterAsync(7, null, null, "tiroir", null, null, 1, "Caisse 1"))).Champ);
        p.Membre = p.Membre with { MoisVerse = false };
        Assert.Equal("mois", (await Assert.ThrowsAsync<RegleMetierException>(() =>
            Verser(p).ExecuterAsync(7, new DateOnly(2027, 1, 1), null, "tiroir", null, null, 1, "Caisse 1"))).Champ);
        Assert.Empty(p.Versements);
    }

    [Fact]
    public async Task Annulation_avec_motif_et_argent_rendu_au_tiroir_de_la_caisse_ouverte()
    {
        var p = new PersonnelEnMemoire
        {
            Avance = new AvancePersonnel(20, 7, Horloge.Aujourdhui, 3000, "tiroir", "BS-000010", null, "Titulaire", null, null)
        };
        var annuler = new AnnulerPersonnel(p, Titulaire, Horloge, new JournalEspion(), new SessionsEnMemoire());
        Assert.Equal("motif", (await Assert.ThrowsAsync<RegleMetierException>(() => annuler.AvanceAsync(20, " ", 1, "Caisse 1"))).Champ);
        await Assert.ThrowsAsync<RegleMetierException>(() => annuler.AvanceAsync(20, "Erreur de montant", 1, "Autre poste"));
        await annuler.AvanceAsync(20, "Erreur de montant", 1, "Caisse 1");
        var a = Assert.Single(p.AnnulationsAvance);
        Assert.Equal((1L, "Caisse 1", Horloge.Aujourdhui), (a.SessionId!.Value, a.Poste, a.Jour));

        p.Avance = p.Avance with { AnnuleeLe = DateTime.UtcNow, MotifAnnulation = "déjà" };
        await Assert.ThrowsAsync<RegleMetierException>(() => annuler.AvanceAsync(20, "Encore", 1, "Caisse 1"));
    }

    [Fact]
    public async Task Bon_du_tiroir_d_une_avance_ne_se_corrige_pas_depuis_la_caisse()
    {
        var tiroir = new TiroirPersonnelEnMemoire();
        var corriger = new CorrigerMouvementTiroir(tiroir, new SessionsEnMemoire(), Titulaire, new JournalEspion());
        var e = await Assert.ThrowsAsync<RegleMetierException>(() => corriger.ExecuterAsync(5, "Erreur", 1, "Caisse 1"));
        Assert.Contains("Finances › Personnel", e.Message);
    }

    [Fact]
    public async Task Fiche_du_membre_nom_et_salaire_controles()
    {
        var p = new PersonnelEnMemoire();
        var enregistrer = new EnregistrerMembrePersonnel(p, Titulaire, new JournalEspion());
        Assert.Equal("nom", (await Assert.ThrowsAsync<RegleMetierException>(() => enregistrer.ExecuterAsync(null, " ", null, null, 1000, null, null, true, 1))).Champ);
        Assert.Equal("salaire", (await Assert.ThrowsAsync<RegleMetierException>(() => enregistrer.ExecuterAsync(null, "Membre", null, null, -1, null, null, true, 1))).Champ);
        await enregistrer.ExecuterAsync(null, "  Membre fictif 2 ", " ", 3, 25000, 4000, null, true, 1);
        var m = Assert.Single(p.MembresEcrits);
        Assert.Equal(("Membre fictif 2", (string?)null, 3L, 4000m), (m.Nom, m.Fonction, m.UtilisateurId!.Value, m.PlafondAvance!.Value));
    }
}

/// <summary>Tiroir en mémoire : un seul bon, celui d'une avance au personnel.</summary>
internal sealed class TiroirPersonnelEnMemoire : ITiroir
{
    public Task<MouvementTiroirEcrit> EnregistrerAsync(MouvementTiroirAEcrire m, CancellationToken ct = default) => throw new NotSupportedException();
    public Task<MouvementTiroir?> LireAsync(long id, CancellationToken ct = default) => Task.FromResult<MouvementTiroir?>(new MouvementTiroir(id, "BS-000005",
        DateTime.UtcNow, 1, "Titulaire", "Caisse 1", 1, CorrigerMouvementTiroir.MotifAvancePersonnel, "Avance au personnel", "sortie", "depense", 3000,
        "salaires", "Avance au personnel", null, null, null, null, null, null, null, false));
    public Task<PageMouvementsTiroir> ListerAsync(FiltreMouvementsTiroir f, DemandePage p, CancellationToken ct = default) => throw new NotSupportedException();
    public Task<MouvementTiroirEcrit> CorrigerAsync(MouvementTiroir o, long s, string poste, string motif, long u, CancellationToken ct = default) =>
        throw new InvalidOperationException("ne doit pas être corrigé");
    public Task<RegularisationARendre?> RegularisationARendreAsync(long venteId, CancellationToken ct = default) => Task.FromResult<RegularisationARendre?>(null);
}

/// <summary>Services ponctuels en mémoire : paiements gardés pour le contrôle.</summary>
internal sealed class ServicesEnMemoire : IServicesPonctuels
{
    public List<PaiementServiceAEcrire> Paiements { get; } = [];
    public List<AnnulationPersonnel> Annulations { get; } = [];
    public PaiementService? Existant { get; set; }
    public Task<Page<PaiementService>> ListerAsync(DateOnly? du, DateOnly? au, DemandePage page, CancellationToken ct = default) =>
        Task.FromResult(new Page<PaiementService>([], 0, 1, page.Taille));
    public Task<IReadOnlyList<string>> BeneficiairesAsync(CancellationToken ct = default) => Task.FromResult<IReadOnlyList<string>>([]);
    public Task<long> PayerAsync(PaiementServiceAEcrire p, CancellationToken ct = default) { Paiements.Add(p); return Task.FromResult(40L); }
    public Task<PaiementService?> LireAsync(long id, CancellationToken ct = default) => Task.FromResult(Existant);
    public Task AnnulerAsync(AnnulationPersonnel a, CancellationToken ct = default) { Annulations.Add(a); return Task.CompletedTask; }
    public Task<RecuServicePonctuel?> RecuAsync(long id, CancellationToken ct = default) => Task.FromResult<RecuServicePonctuel?>(null);
}

public class ServicesPonctuelsTests
{
    private static readonly HorlogeFixe Horloge = new(new DateOnly(2026, 12, 17));
    private static DroitsFactices Titulaire => new("tresorerie.gerer", "caisse.cloturer") { Titulaire = true };
    private static DroitsFactices Employe => new("tresorerie.gerer", "caisse.cloturer", "caisse.ouvrir_tiroir");

    private static PayerServicePonctuel Payer(ServicesEnMemoire s, DroitsFactices? d = null, JournalEspion? j = null) =>
        new(s, d ?? Titulaire, Horloge, j ?? new JournalEspion(), new SessionsEnMemoire { Especes = 20000 }, new TresorerieEnMemoire());

    [Fact]
    public async Task Reserve_au_titulaire()
    {
        var s = new ServicesEnMemoire();
        await Assert.ThrowsAsync<DroitRefuseException>(() => Payer(s, Employe).ExecuterAsync("Personne fictive", "menage", null, 1500, "tiroir", null, null, 1, "Caisse 1"));
        await Assert.ThrowsAsync<DroitRefuseException>(() => new ConsulterServicesPonctuels(s, Employe).ListerAsync(1, null, null, new DemandePage()));
        await Assert.ThrowsAsync<DroitRefuseException>(() =>
            new AnnulerServicePonctuel(s, Employe, Horloge, new JournalEspion(), new SessionsEnMemoire()).ExecuterAsync(40, "Erreur", 1, "Caisse 1"));
        Assert.Empty(s.Paiements);
    }

    [Fact]
    public async Task Paiement_du_tiroir_journalise_sans_le_nom()
    {
        var s = new ServicesEnMemoire();
        var j = new JournalEspion();
        await Payer(s, j: j).ExecuterAsync("  Personne fictive ", "Serrurerie", "porte de la réserve", 3500, "tiroir", null, " clé neuve ", 1, "Caisse 1");
        var p = Assert.Single(s.Paiements);
        Assert.Equal(("Personne fictive", "serrurerie", "porte de la réserve", 3500m, "tiroir", 1L, "clé neuve"),
            (p.Beneficiaire, p.Service, p.Precision, p.Montant, p.Source, p.SessionId!.Value, p.Note));
        Assert.Equal(Horloge.Aujourdhui, p.Date);
        Assert.Contains("service_ponctuel_paye", j.Actions);
        Assert.DoesNotContain(j.Details, d => d.Values.Any(v => v as string == "Personne fictive"));
    }

    [Fact]
    public async Task Paiement_controle_personne_service_et_compte()
    {
        var s = new ServicesEnMemoire();
        Assert.Equal("beneficiaire", (await Assert.ThrowsAsync<RegleMetierException>(() => Payer(s).ExecuterAsync(" ", "menage", null, 1500, "tiroir", null, null, 1, "Caisse 1"))).Champ);
        Assert.Equal("precision", (await Assert.ThrowsAsync<RegleMetierException>(() => Payer(s).ExecuterAsync("X", "autre", null, 1500, "tiroir", null, null, 1, "Caisse 1"))).Champ);
        Assert.Equal("compte", (await Assert.ThrowsAsync<RegleMetierException>(() => Payer(s).ExecuterAsync("X", "livraison", null, 1500, "tresorerie", null, null, 1, null))).Champ);
        Assert.Equal("source", (await Assert.ThrowsAsync<RegleMetierException>(() => Payer(s).ExecuterAsync("X", "livraison", null, 1500, "tiroir", null, null, 1, "Autre poste"))).Champ);
        await Payer(s).ExecuterAsync("X", "livraison", null, 1500, "tresorerie", 2, null, 1, null);
        Assert.Equal(2L, Assert.Single(s.Paiements).CompteId);
    }

    [Fact]
    public async Task Annulation_avec_motif_une_seule_fois()
    {
        var s = new ServicesEnMemoire
        {
            Existant = new PaiementService(40, Horloge.Aujourdhui, "X", "menage", null, 1500, "tiroir", "BS-000001", null, "Titulaire", null, null)
        };
        var annuler = new AnnulerServicePonctuel(s, Titulaire, Horloge, new JournalEspion(), new SessionsEnMemoire());
        Assert.Equal("motif", (await Assert.ThrowsAsync<RegleMetierException>(() => annuler.ExecuterAsync(40, "x", 1, "Caisse 1"))).Champ);
        await annuler.ExecuterAsync(40, "Erreur de montant", 1, "Caisse 1");
        Assert.Equal((1L, "Caisse 1"), (Assert.Single(s.Annulations).SessionId!.Value, s.Annulations[0].Poste));
        s.Existant = s.Existant with { AnnuleeLe = DateTime.UtcNow, MotifAnnulation = "déjà" };
        await Assert.ThrowsAsync<RegleMetierException>(() => annuler.ExecuterAsync(40, "Encore une fois", 1, "Caisse 1"));
    }

    [Fact]
    public async Task Avance_refusee_a_un_membre_sans_salaire()
    {
        var p = new PersonnelEnMemoire();
        p.Membre = p.Membre with { SalaireNet = 0 };
        var e = await Assert.ThrowsAsync<RegleMetierException>(() =>
            new AvancerPersonnel(p, Titulaire, Horloge, new JournalEspion(), new SessionsEnMemoire { Especes = 20000 }, new TresorerieEnMemoire())
                .ExecuterAsync(7, 1000, "tiroir", null, null, 1, "Caisse 1"));
        Assert.Equal("montant", e.Champ);
        Assert.Empty(p.Avances);
    }
}
