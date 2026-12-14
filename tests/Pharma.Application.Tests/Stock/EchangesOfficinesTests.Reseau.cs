using System.Reflection;
using System.Security.Cryptography.X509Certificates;
using Pharma.Application.Commun;
using Pharma.Application.Referentiels;
using Pharma.Application.Stock;
using Pharma.Application.Synchronisation;
using Pharma.Domain.Commun;
using Pharma.Domain.Referentiels;
using Pharma.Shared;

namespace Pharma.Application.Tests.Stock;

/// <summary>
/// Lot 2c (« go lot 2c » du 2026-12-09, scripts 225 et central 109) : demandes entre officines du groupe par le central. Relève : transmission,
/// refus de transmission (raison claire, demande gardée), abandon d'une demande close avant l'envoi, annulation et clôture au central, file
/// appliquée avec chevauchement, signal « confreres », panne du central sans perte. Demandes reçues : droit, quantités, raison de refus,
/// réponse enregistrée seulement si le central l'accepte. Lien d'une fiche à une officine du groupe.
/// </summary>
public partial class EchangesOfficinesTests
{
    private static readonly Guid OfficineGroupeA = Guid.Parse("aaaaaaaa-0000-0000-0000-000000000001");
    private static readonly Guid OfficineLegereA = Guid.Parse("bbbbbbbb-0000-0000-0000-000000000001");

    private sealed class ReseauFaux : IDemandesConfrereReseau
    {
        public List<DemandeReseauAEnvoyer> AEnvoyer { get; } = [];
        public Dictionary<long, (Guid? Central, string Etat, string? Raison)> Etats { get; } = [];
        public List<(long, Guid, string)> AAnnuler { get; } = [];
        public List<(long, Guid)> ACloturer { get; } = [];
        public DateTime? Curseur { get; set; }
        public List<DemandeCentraleConfrere> Appliquees { get; } = [];
        public BilanFileConfreres Bilan { get; set; } = new(0, 0);
        public int Abandonnees { get; set; }
        public Dictionary<long, DemandeRecue> Recues { get; } = [];
        public (long Id, string Etat, string? Raison, IReadOnlyList<QuantiteAccordee>? Q, JournalDansTransaction J)? Reponse { get; private set; }
        public (long Confrere, Guid? Officine, JournalDansTransaction J)? Lien { get; private set; }
        public List<(long, Guid, IReadOnlyList<LotRemis>)> ARemettre { get; } = [];
        public List<long> Remises { get; } = [];
        public Dictionary<int, long> ProduitsLocaux { get; } = [];

        public Task<IReadOnlyList<(long Id, Guid CentralId, IReadOnlyList<LotRemis> Lots)>> ARemettreAsync(int max, CancellationToken ct = default) =>
            Task.FromResult<IReadOnlyList<(long, Guid, IReadOnlyList<LotRemis>)>>(ARemettre);
        public Task MarquerRemiseAsync(long id, CancellationToken ct = default) { Remises.Add(id); return Task.CompletedTask; }
        public Task<IReadOnlyDictionary<int, long>> ProduitsLocauxAsync(IReadOnlyList<LigneDemandeReseau> lignes, CancellationToken ct = default) =>
            Task.FromResult<IReadOnlyDictionary<int, long>>(ProduitsLocaux);

        public Task<IReadOnlyList<DemandeReseauAEnvoyer>> AEnvoyerAsync(int max, CancellationToken ct = default) =>
            Task.FromResult<IReadOnlyList<DemandeReseauAEnvoyer>>(AEnvoyer.Take(max).ToList());
        public Task MarquerEnvoyeeAsync(long id, Guid centralId, CancellationToken ct = default) { Etats[id] = (centralId, "envoyee", null); return Task.CompletedTask; }
        public Task MarquerNonTransmiseAsync(long id, string raison, CancellationToken ct = default) { Etats[id] = (null, "refusee", raison); return Task.CompletedTask; }
        public Task<int> AbandonnerNonTransmisesAsync(CancellationToken ct = default) => Task.FromResult(Abandonnees);
        public Task<IReadOnlyList<(long Id, Guid CentralId, string Raison)>> AAnnulerAsync(int max, CancellationToken ct = default) =>
            Task.FromResult<IReadOnlyList<(long, Guid, string)>>(AAnnuler);
        public Task<IReadOnlyList<(long Id, Guid CentralId)>> ACloturerAsync(int max, CancellationToken ct = default) =>
            Task.FromResult<IReadOnlyList<(long, Guid)>>(ACloturer);
        public Task MarquerEtatAsync(long id, string etat, CancellationToken ct = default) { Etats[id] = (Etats.GetValueOrDefault(id).Central, etat, null); return Task.CompletedTask; }
        public Task<DateTime?> CurseurAsync(CancellationToken ct = default) => Task.FromResult(Curseur);
        public Task<BilanFileConfreres> AppliquerAsync(IReadOnlyList<DemandeCentraleConfrere> file, DateTime? curseurUtc, CancellationToken ct = default)
        {
            Appliquees.AddRange(file);
            Curseur = curseurUtc;
            return Task.FromResult(Bilan);
        }
        public Task<Page<DemandeRecue>> RecuesAsync(string? etat, DemandePage page, CancellationToken ct = default) =>
            Task.FromResult(new Page<DemandeRecue>(Recues.Values.ToList(), Recues.Count, 1, page.Taille));
        public Task<DemandeRecue?> RecueAsync(long id, CancellationToken ct = default) => Task.FromResult(Recues.GetValueOrDefault(id));
        public Task<int> RecuesATraiterAsync(CancellationToken ct = default) => Task.FromResult(Recues.Count);
        public Task EnregistrerReponseAsync(long id, string etat, string? raison, IReadOnlyList<QuantiteAccordee>? quantites, long utilisateurId,
            JournalDansTransaction journal, CancellationToken ct = default)
        {
            Reponse = (id, etat, raison, quantites, journal);
            return Task.CompletedTask;
        }
        public Task RelierAsync(long confrereId, Guid? officine, long utilisateurId, JournalDansTransaction journal, CancellationToken ct = default)
        {
            Lien = (confrereId, officine, journal);
            return Task.CompletedTask;
        }
        // H2-1 : mise en relation avec une officine légère
        public (long Confrere, Guid Relation, JournalDansTransaction J)? RelationEnregistree { get; private set; }
        public (long Confrere, JournalDansTransaction J)? RelationRetiree { get; private set; }
        public bool ASuivre { get; set; }
        public List<RelationLegereCentrale> RelationsAppliquees { get; } = [];
        public Task EnregistrerRelationAsync(long confrereId, Guid relation, long utilisateurId, JournalDansTransaction journal, CancellationToken ct = default)
        {
            RelationEnregistree = (confrereId, relation, journal);
            return Task.CompletedTask;
        }
        public Task RetirerRelationAsync(long confrereId, long utilisateurId, JournalDansTransaction journal, CancellationToken ct = default)
        {
            RelationRetiree = (confrereId, journal);
            return Task.CompletedTask;
        }
        public (long Confrere, Guid Officine, JournalDansTransaction J)? RelationPasseeRetiree { get; private set; }
        public Task RetirerRelationPasseeAsync(long confrereId, Guid officine, long utilisateurId, JournalDansTransaction journal, CancellationToken ct = default)
        {
            RelationPasseeRetiree = (confrereId, officine, journal);
            return Task.CompletedTask;
        }
        public Task<bool> RelationsASuivreAsync(CancellationToken ct = default) => Task.FromResult(ASuivre);
        public Task<int> AppliquerRelationsAsync(IReadOnlyList<RelationLegereCentrale> relations, CancellationToken ct = default)
        {
            RelationsAppliquees.AddRange(relations);
            return Task.FromResult(relations.Count);
        }
    }

    private sealed class CentralConfreres : IClientConfreresCentral
    {
        public string StatutDemande { get; set; } = "ok";
        public string StatutEcriture { get; set; } = "ok";
        public Exception? Panne { get; set; }
        public List<DemandeCentraleConfrere> File { get; } = [];
        public DateTime? DepuisDemande { get; private set; }
        public List<string> Appels { get; } = [];
        public (bool Accepte, string? Raison, IReadOnlyList<QuantiteAccordee>? Q)? Reponse { get; private set; }

        private void Appel(string nom) { Appels.Add(nom); if (Panne is not null) throw Panne; }
        public Task<IReadOnlyList<OfficineGroupe>> OfficinesAsync(string adresse, CancellationToken ct = default)
        {
            Appel("officines");
            return Task.FromResult<IReadOnlyList<OfficineGroupe>>([new(OfficineGroupeA, "Pharmacie du Groupe", "021", "16", "Alger-Centre"),
                new(OfficineLegereA, "Pharmacie Légère", null, "31", null, RegleRelationsLegeres.Legere)]);
        }
        public Task<(string Statut, Guid? Id)> DemanderAsync(string adresse, DemandeReseauAEnvoyer demande, CancellationToken ct = default)
        {
            Appel("demander:" + demande.Numero);
            return Task.FromResult((StatutDemande, StatutDemande == "ok" ? Guid.NewGuid() : (Guid?)null));
        }
        public Task<IReadOnlyList<DemandeCentraleConfrere>> FileAsync(string adresse, DateTime? depuisUtc, CancellationToken ct = default)
        {
            Appel("file");
            DepuisDemande = depuisUtc;
            return Task.FromResult<IReadOnlyList<DemandeCentraleConfrere>>(File);
        }
        public Task<string> RepondreAsync(string adresse, Guid id, bool accepte, string? raison, IReadOnlyList<QuantiteAccordee>? quantites, CancellationToken ct = default)
        {
            Appel("repondre");
            Reponse = (accepte, raison, quantites);
            return Task.FromResult(StatutEcriture);
        }
        public IReadOnlyList<LotRemis>? LotsRemis { get; private set; }
        public Task<string> RemettreAsync(string adresse, Guid id, IReadOnlyList<LotRemis> lots, CancellationToken ct = default)
        {
            Appel("remettre");
            LotsRemis = lots;
            return Task.FromResult(StatutEcriture);
        }
        public Task<string> AnnulerAsync(string adresse, Guid id, string raison, CancellationToken ct = default) { Appel("annuler:" + raison); return Task.FromResult(StatutEcriture); }
        public Task<string> CloturerAsync(string adresse, Guid id, CancellationToken ct = default) { Appel("cloturer"); return Task.FromResult(StatutEcriture); }
        // H2-1
        public string StatutRelation { get; set; } = "envoyee";
        public string? AgrementDemande { get; private set; }
        public List<RelationLegereCentrale> Relations { get; } = [];
        public Task<(string Statut, Guid? Id)> DemanderRelationAsync(string adresse, string agrement, CancellationToken ct = default)
        {
            Appel("relation");
            AgrementDemande = agrement;
            return Task.FromResult((StatutRelation, StatutRelation == "envoyee" ? Guid.NewGuid() : (Guid?)null));
        }
        public Task<string> RetirerRelationAsync(string adresse, Guid id, CancellationToken ct = default) { Appel("retrait_relation"); return Task.FromResult(StatutEcriture); }
        public Task<IReadOnlyList<RelationLegereCentrale>> RelationsAsync(string adresse, CancellationToken ct = default)
        {
            Appel("relations");
            return Task.FromResult<IReadOnlyList<RelationLegereCentrale>>(Relations);
        }
        // Script central 131
        public List<RelationPasseeCentrale> Passees { get; } = [];
        public Guid? PasseeRetiree { get; private set; }
        public Task<IReadOnlyList<RelationPasseeCentrale>> RelationsPasseesAsync(string adresse, CancellationToken ct = default)
        {
            Appel("relations_passees");
            return Task.FromResult<IReadOnlyList<RelationPasseeCentrale>>(Passees);
        }
        public Task<string> RetirerRelationPasseeAsync(string adresse, Guid id, CancellationToken ct = default)
        {
            Appel("retrait_relation_passee");
            PasseeRetiree = id;
            return Task.FromResult(StatutEcriture);
        }
    }

    private sealed class CertificatReseau(bool present) : ICertificatSync
    {
        public CertificatSyncInfo? Lire() => present ? new("e".PadRight(64, 'e'), DateTime.UtcNow.AddYears(1), "a".PadRight(64, 'a')) : null;
        public string NouvelleDemande() => throw new NotSupportedException();
        public void Installer(string certificatPem, string autoritePem, string? epinglage) => throw new NotSupportedException();
        public X509Certificate2? CertificatClient() => null;
        public X509Certificate2? Autorite() => null;
    }

    private static IEnvoiSyncDepot SyncReseau()
    {
        var sync = DispatchProxy.Create<IEnvoiSyncDepot, ReseauxDuPosteTests.DepotParametres>();
        ((ReseauxDuPosteTests.DepotParametres)(object)sync).Parametres = new ParametresEnvoiSync(true, Guid.NewGuid(), 1, ContratSync.VersionV1, 0, 0,
            "https://central.exemple:5090", DateTime.UtcNow.AddDays(-1), null, null, null, null, "filtres", false, 0, 0);
        return sync;
    }

    private static readonly DateTime MaintenantReseau = new(2026, 12, 9, 10, 0, 0, DateTimeKind.Utc);

    private static DemandeCentraleConfrere Centrale(string sens, DateTime modifie, string etat = "envoyee") =>
        new(sens, Guid.NewGuid(), "DEM-2026-00007", OfficineGroupeA, "Pharmacie du Groupe", "021", "16", "Amina", true,
            [new(1, "Doliprane 1 g", "09/01A/001", "6130000000001", 2)], etat, null, null, null, MaintenantReseau.AddHours(20), MaintenantReseau, modifie);

    private static DemandeRecue DemandeRecueEssai(long id = 3, string etat = "envoyee", DateTime? echeance = null) =>
        new(id, Guid.NewGuid(), "DEM-2026-00007", "Pharmacie du Groupe", "021", "16 - Alger", null, "Amina", true,
            [new(1, "Doliprane 1 g", "09/01A/001", null, 3), new(2, "Amoxicilline 1 g", null, null, 2)], etat, null, null, null,
            echeance ?? MaintenantReseau.AddHours(20), MaintenantReseau.AddHours(-1), MaintenantReseau.AddHours(-1), null, null, null, null);

    private static (ReleverDemandesConfrere Cas, ReseauFaux Depot, CentralConfreres Central, Signaux Signaux) CreerReleve(bool certificat = true)
    {
        var depot = new ReseauFaux();
        var central = new CentralConfreres();
        var signaux = new Signaux();
        return (new ReleverDemandesConfrere(depot, central, SyncReseau(), new CertificatReseau(certificat), new Horloge(), signaux), depot, central, signaux);
    }

    private sealed class MotifsRefus : IMotifsReglables
    {
        public Task<IReadOnlyList<MotifReglable>> ListerAsync(string? liste, CancellationToken ct = default) =>
            Task.FromResult<IReadOnlyList<MotifReglable>>(liste != RegleMotifs.RefusDemandeConfrere ? [] :
            [
                new(1, RegleMotifs.RefusDemandeConfrere, "plus_en_stock", "Plus en stock", true, false, 10),
                new(2, RegleMotifs.RefusDemandeConfrere, "autre", "Autre (préciser)", true, true, 999)
            ]);
        public Task<long> CreerAsync(string liste, string code, string libelle, CancellationToken ct = default) => throw new NotSupportedException();
        public Task<bool> ModifierAsync(long id, string libelle, bool actif, CancellationToken ct = default) => throw new NotSupportedException();
    }

    private static (GererDemandesRecues Cas, ReseauFaux Depot, CentralConfreres Central, Signaux Signaux) CreerRecues()
    {
        var depot = new ReseauFaux();
        depot.Recues[3] = DemandeRecueEssai();
        var central = new CentralConfreres();
        var signaux = new Signaux();
        return (new GererDemandesRecues(depot, central, SyncReseau(), new CertificatReseau(true), new Horloge(), new Droits(), new MotifsActifs(new MotifsRefus()),
            new Faux(), signaux), depot, central, signaux);
    }

    // ---------------------------------------------------------------- Relève

    [Fact]
    public async Task Releve_sans_synchronisation_activee_ne_contacte_pas_le_central()
    {
        var (cas, _, central, signaux) = CreerReleve(certificat: false);
        var r = await cas.ExecuterAsync();
        Assert.Equal(ResultatReleveConfreres.NonActivee, r.Arret);
        Assert.Empty(central.Appels);
        Assert.Empty(signaux.Recus);
    }

    [Fact]
    public async Task Releve_transmet_les_demandes_puis_lit_la_file_et_previent_les_postes()
    {
        var (cas, depot, central, signaux) = CreerReleve();
        depot.AEnvoyer.Add(new(5, "DEM-2026-00005", OfficineGroupeA, "Karim", true, [new(1, "Doliprane 1 g", null, null, 2)]));
        var r = await cas.ExecuterAsync();
        Assert.Null(r.Arret);
        Assert.Equal(1, r.Envoyees);
        Assert.Equal("envoyee", depot.Etats[5].Etat);
        Assert.NotNull(depot.Etats[5].Central);
        Assert.Equal(["demander:DEM-2026-00005", "file"], central.Appels);
        Assert.Contains(Pharma.Application.Caisse.SortesSignal.Confreres, signaux.Recus);
    }

    [Theory]
    [InlineData("hors_groupe", "ne fait plus partie de votre groupe")]
    [InlineData("indisponible_rs4", "coupées au central")]
    [InlineData("limite", "30 au plus")]
    public async Task Refus_de_transmission_garde_la_demande_avec_une_raison_claire(string statut, string attendu)
    {
        var (cas, depot, central, _) = CreerReleve();
        central.StatutDemande = statut;
        depot.AEnvoyer.Add(new(5, "DEM-2026-00005", OfficineGroupeA, "Karim", false, [new(1, "Doliprane 1 g", null, null, 2)]));
        var r = await cas.ExecuterAsync();
        Assert.Equal(0, r.Envoyees);
        Assert.Equal("refusee", depot.Etats[5].Etat);
        Assert.Contains(attendu, depot.Etats[5].Raison);
    }

    [Fact]
    public async Task Annulation_et_cloture_partent_au_central_avant_la_lecture()
    {
        var (cas, depot, central, _) = CreerReleve();
        depot.AAnnuler.Add((6, Guid.NewGuid(), "Patient parti"));
        depot.ACloturer.Add((7, Guid.NewGuid()));
        await cas.ExecuterAsync();
        Assert.Equal(["annuler:Patient parti", "cloturer", "file"], central.Appels);
        Assert.Equal("annulee", depot.Etats[6].Etat);
        Assert.Equal("recue", depot.Etats[7].Etat);
    }

    [Fact]
    public async Task Annulation_refusee_au_central_ne_change_pas_l_etat_local()
    {
        var (cas, depot, central, _) = CreerReleve();
        central.StatutEcriture = "fige";
        depot.AAnnuler.Add((6, Guid.NewGuid(), "Patient parti"));
        await cas.ExecuterAsync();
        Assert.False(depot.Etats.ContainsKey(6));   // l'état réel arrive avec la file
    }

    [Fact]
    public async Task File_relue_avec_chevauchement_et_curseur_avance_au_plus_recent()
    {
        var (cas, depot, central, _) = CreerReleve();
        depot.Curseur = MaintenantReseau.AddMinutes(-5);
        central.File.Add(Centrale("recue", MaintenantReseau.AddMinutes(-1)));
        central.File.Add(Centrale("envoyee", MaintenantReseau.AddMinutes(-3)));
        depot.Bilan = new(1, 1);
        var r = await cas.ExecuterAsync();
        Assert.Equal(MaintenantReseau.AddMinutes(-5) - ReleverDemandesConfrere.Chevauchement, central.DepuisDemande);
        Assert.Equal(MaintenantReseau.AddMinutes(-1), depot.Curseur);
        Assert.Equal(2, depot.Appliquees.Count);
        Assert.Equal(1, r.Recues);
    }

    [Fact]
    public async Task File_vide_ne_touche_ni_la_base_ni_les_postes()
    {
        var (cas, depot, _, signaux) = CreerReleve();
        depot.Curseur = MaintenantReseau;
        await cas.ExecuterAsync();
        Assert.Empty(depot.Appliquees);
        Assert.Equal(MaintenantReseau, depot.Curseur);
        Assert.Empty(signaux.Recus);
    }

    [Fact]
    public async Task Central_injoignable_arrete_la_releve_sans_rien_perdre()
    {
        var (cas, depot, central, _) = CreerReleve();
        central.Panne = new HttpRequestException("refusé");
        depot.AEnvoyer.Add(new(5, "DEM-2026-00005", OfficineGroupeA, "Karim", true, [new(1, "Doliprane 1 g", null, null, 2)]));
        var r = await cas.ExecuterAsync();
        Assert.Equal(ResultatReleveConfreres.Injoignable, r.Arret);
        Assert.False(depot.Etats.ContainsKey(5));   // toujours « a_envoyer » : transmise au passage suivant
    }

    // ---------------------------------------------------------------- Règles

    [Fact]
    public void Quantites_une_par_ligne_entre_zero_et_la_demande_au_moins_une_servie()
    {
        var d = DemandeRecueEssai();
        var q = RegleDemandesReseau.Quantites(d, [new(1, 2)]);
        Assert.Equal([new QuantiteAccordee(1, 2), new QuantiteAccordee(2, 0)], q);
        Assert.Throws<RegleMetierException>(() => RegleDemandesReseau.Quantites(d, [new(1, 4)]));
        Assert.Throws<RegleMetierException>(() => RegleDemandesReseau.Quantites(d, [new(1, 0), new(2, 0)]));
        Assert.Throws<RegleMetierException>(() => RegleDemandesReseau.Quantites(d, [new(9, 1)]));
        Assert.Throws<RegleMetierException>(() => RegleDemandesReseau.Quantites(d, [new(1, 1), new(1, 1)]));
        Assert.Throws<RegleMetierException>(() => RegleDemandesReseau.Quantites(d, null));
    }

    [Fact]
    public void Nom_de_l_employe_transmis_propre_et_borne()
    {
        Assert.Equal("Amina Benali", RegleDemandesReseau.Employe("  Amina   Benali "));
        Assert.Equal("Employé", RegleDemandesReseau.Employe(" "));
        Assert.Equal(RegleDemandesReseau.EmployeMax, RegleDemandesReseau.Employe(new string('x', 120)).Length);
    }

    // ---------------------------------------------------------------- Demandes reçues

    [Fact]
    public async Task Accepter_envoie_les_quantites_puis_enregistre_et_journalise()
    {
        var (cas, depot, central, signaux) = CreerRecues();
        await cas.AccepterAsync(3, [new(1, 3), new(2, 1)], Assistant);
        Assert.True(central.Reponse!.Value.Accepte);
        Assert.Equal("acceptee", depot.Reponse!.Value.Etat);
        Assert.Equal("demande_recue_acceptee", depot.Reponse.Value.J.Action);
        Assert.Equal("Amina", depot.Reponse.Value.J.Details!["employe_demandeur"]);
        Assert.Contains(Pharma.Application.Caisse.SortesSignal.Confreres, signaux.Recus);
    }

    [Fact]
    public async Task Sans_le_droit_d_echanger_la_reponse_est_refusee()
    {
        var (cas, _, central, _) = CreerRecues();
        await Assert.ThrowsAnyAsync<Exception>(() => cas.AccepterAsync(3, [new(1, 1)], Vendeur));
        Assert.Empty(central.Appels);
    }

    [Fact]
    public async Task Refuser_exige_une_raison_de_la_liste_et_un_texte_pour_autre()
    {
        var (cas, depot, central, _) = CreerRecues();
        await Assert.ThrowsAsync<RegleMetierException>(() => cas.RefuserAsync(3, "autre", null, Assistant));
        await Assert.ThrowsAsync<RegleMetierException>(() => cas.RefuserAsync(3, "inconnu", null, Assistant));
        Assert.Empty(central.Appels);
        await cas.RefuserAsync(3, "autre", "Rupture chez le grossiste", Assistant);
        Assert.False(central.Reponse!.Value.Accepte);
        Assert.Equal("Autre : Rupture chez le grossiste", central.Reponse.Value.Raison);
        Assert.Equal("refusee", depot.Reponse!.Value.Etat);
    }

    [Fact]
    public async Task Reponse_refusee_par_le_central_n_est_pas_enregistree()
    {
        var (cas, depot, central, _) = CreerRecues();
        central.StatutEcriture = "fige";
        var e = await Assert.ThrowsAsync<RegleMetierException>(() => cas.AccepterAsync(3, [new(1, 1)], Assistant));
        Assert.Contains("déjà changé d'état", e.Message);
        Assert.Null(depot.Reponse);
    }

    [Fact]
    public async Task Demande_expiree_au_central_est_notee_expiree()
    {
        var (cas, depot, central, _) = CreerRecues();
        central.StatutEcriture = "expiree";
        await Assert.ThrowsAsync<RegleMetierException>(() => cas.AccepterAsync(3, [new(1, 1)], Assistant));
        Assert.Equal("expiree", depot.Reponse!.Value.Etat);
    }

    [Fact]
    public async Task Demande_deja_traitee_ou_echue_ne_se_repond_plus()
    {
        var (cas, depot, central, _) = CreerRecues();
        depot.Recues[4] = DemandeRecueEssai(4, etat: "acceptee");
        depot.Recues[5] = DemandeRecueEssai(5, echeance: MaintenantReseau.AddMinutes(-1));
        await Assert.ThrowsAsync<RegleMetierException>(() => cas.AccepterAsync(4, [new(1, 1)], Assistant));
        await Assert.ThrowsAsync<RegleMetierException>(() => cas.AccepterAsync(5, [new(1, 1)], Assistant));
        Assert.Empty(central.Appels);
    }

    [Fact]
    public async Task Relier_une_fiche_exige_une_officine_du_groupe()
    {
        var (cas, depot, _, _) = CreerRecues();
        await Assert.ThrowsAsync<RegleMetierException>(() => cas.RelierAsync(10, Guid.NewGuid(), Assistant));
        await cas.RelierAsync(10, OfficineGroupeA, Assistant);
        Assert.Equal(OfficineGroupeA, depot.Lien!.Value.Officine);
        Assert.Equal("Pharmacie du Groupe", depot.Lien.Value.J.Details!["officine_groupe"]);
        await cas.RelierAsync(10, null, Assistant);   // déliée : circuit local (pharmacie hors Tracodex)
        Assert.Null(depot.Lien!.Value.Officine);
    }

    [Fact]
    public async Task Central_injoignable_a_la_reponse_message_clair_rien_enregistre()
    {
        var (cas, depot, central, _) = CreerRecues();
        central.Panne = new HttpRequestException("refusé");
        var e = await Assert.ThrowsAsync<RegleMetierException>(() => cas.AccepterAsync(3, [new(1, 1)], Assistant));
        Assert.Contains("injoignable", e.Message);
        Assert.Null(depot.Reponse);
    }
}
