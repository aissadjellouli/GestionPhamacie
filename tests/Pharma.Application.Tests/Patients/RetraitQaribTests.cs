using System.Reflection;
using System.Security.Cryptography.X509Certificates;
using Pharma.Application.Commun;
using Pharma.Application.Patients.Qarib;
using Pharma.Application.Securite;
using Pharma.Application.Synchronisation;
using Pharma.Application.Vitrine;
using Pharma.Domain.Commun;
using Pharma.Domain.Securite;
using Pharma.Shared;

namespace Pharma.Application.Tests.Patients;

/// <summary>
/// Tracodex Qarib, lot E3 : retrait d'une réservation par son code à la caisse (forme du code, droits, statuts du central avec message clair, aucune ligne
/// psychotrope ou sensible, code jamais journalisé) et rattrapage de l'encaissement (central injoignable : la ligne reste en file, jamais de blocage).
/// Central, base et droits sont simulés en mémoire.
/// </summary>
public class RetraitQaribTests
{
    private static readonly DateTime Maintenant = new(2026, 12, 5, 10, 0, 0, DateTimeKind.Utc);
    private static readonly Guid Officine = Guid.Parse("11111111-2222-3333-4444-000000000212");
    private const long Vendeuse = 9, SansDroit = 10;
    private const string Reservation = "0b3c8c1e-1f4e-4a54-9d5e-3a6c2f0a7b11";
    private const string CodeSaisi = "abcd-2345";   // normalisé : ABCD2345

    private sealed class Horloge : IHorloge
    {
        public DateTime MaintenantUtc => Maintenant;
        public DateOnly Aujourdhui => DateOnly.FromDateTime(Maintenant);
    }

    private sealed class Droits : IPermissionService
    {
        public Task<bool> APermissionAsync(long u, string permission, CancellationToken ct = default) => Task.FromResult(u != SansDroit);
        public Task<IReadOnlyList<string>> ListerAsync(long u, CancellationToken ct = default) => Task.FromResult<IReadOnlyList<string>>([]);
        public Task<decimal> RemiseMaxAsync(long u, CancellationToken ct = default) => Task.FromResult(0m);
        public Task<bool> EstTitulaireAsync(long u, CancellationToken ct = default) => Task.FromResult(false);
    }

    private sealed class Certificat : ICertificatSync
    {
        public CertificatSyncInfo? Lire() => new("e".PadRight(64, 'e'), DateTime.UtcNow.AddYears(1), "a".PadRight(64, 'a'));
        public string NouvelleDemande() => throw new NotSupportedException();
        public void Installer(string certificatPem, string autoritePem, string? epinglage) => throw new NotSupportedException();
        public X509Certificate2? CertificatClient() => null;
        public X509Certificate2? Autorite() => null;
    }

    /// <summary>Faux dépôt Qarib : seul le réglage est lu.</summary>
    public class DepotReglage : DispatchProxy
    {
        public ReglageQarib Reglage { get; set; } = new(true, 1440, null, true, 3, Maintenant, "Titulaire", null);
        protected override object? Invoke(MethodInfo? m, object?[]? args) =>
            m?.Name == nameof(IQaribDepot.LireReglageAsync) ? Task.FromResult(Reglage) : throw new NotSupportedException(m?.Name);
    }

    private sealed class Classes : IClasseProduitsQarib
    {
        public Dictionary<long, ClasseProduitQarib> Produits { get; } = new()
        {
            [1] = new(1, "DOLIPRANE 1000 mg", "libre", false),
            [2] = new(2, "AMOXICILLINE 500 mg", "libre", false),
            [4] = new(4, "XANAX 0,5 mg", "psychotrope", false),
            [5] = new(5, "PRODUIT SENSIBLE", "libre", true)
        };
        public Task<IReadOnlyList<ClasseProduitQarib>> LireAsync(IReadOnlyCollection<long> ids, CancellationToken ct = default) =>
            Task.FromResult<IReadOnlyList<ClasseProduitQarib>>(ids.Where(Produits.ContainsKey).Select(i => Produits[i]).ToList());
    }

    private sealed class JournalEspion : IJournal
    {
        public List<(string Action, IReadOnlyDictionary<string, object?> Details)> Entrees { get; } = [];
        public Task EcrireAsync(long u, string action, string? table, long? id, IReadOnlyDictionary<string, object?> details, string? droit, CancellationToken ct = default)
        {
            Entrees.Add((action, details));
            return Task.CompletedTask;
        }
    }

    private sealed class Central : IClientQaribCentral
    {
        public Exception? Panne { get; set; }
        public RetraitOuvertCentral Reponse { get; set; } = Ok();
        public string StatutConsommer { get; set; } = "ok";
        public List<string> CodesRecus { get; } = [];
        public List<(string Reservation, string Reference, long Employe)> Consommations { get; } = [];

        public static RetraitOuvertCentral Ok(params LigneRetraitCentrale[] lignes) => new("ok", Reservation, "choix", "Fatima", Maintenant.AddHours(3),
            lignes.Length > 0 ? lignes : [new(2, 2, 1, 480.00m), new(1, 1, 2, 250.00m)]);

        public Task<RetraitOuvertCentral> OuvrirRetraitAsync(string adresse, string code, CancellationToken ct = default)
        {
            if (Panne is not null) throw Panne;
            CodesRecus.Add(code);
            return Task.FromResult(Reponse);
        }
        public Task<string> ConsommerRetraitAsync(string adresse, string reservationId, string reference, long employeId, CancellationToken ct = default)
        {
            if (Panne is not null) throw Panne;
            Consommations.Add((reservationId, reference, employeId));
            return Task.FromResult(StatutConsommer);
        }
        public Task<IReadOnlyList<DemandeCentrale>> ReleverAsync(string adresse, CancellationToken ct = default) => throw new NotSupportedException();
        public Task<byte[]> TelechargerEnveloppeAsync(string adresse, string dossierId, CancellationToken ct = default) => throw new NotSupportedException();
        public Task AccuserReceptionAsync(string adresse, string dossierId, string empreinteHex, CancellationToken ct = default) => throw new NotSupportedException();
        public Task EnvoyerJugementAsync(string adresse, JugementCentral jugement, CancellationToken ct = default) => throw new NotSupportedException();
        public Task SignalerAsync(string adresse, string dossierId, string motif, string? commentaire, long employeId, CancellationToken ct = default) => throw new NotSupportedException();
        public Task<CharteQarib> CharteAsync(string adresse, string langue, CancellationToken ct = default) => throw new NotSupportedException();
        public Task<PropositionCentrale> OfficinesProposablesAsync(string adresse, string dossierId, CancellationToken ct = default) => throw new NotSupportedException();
        public Task<ResultatProposerCentral> ProposerAsync(string adresse, string dossierId, string officineId, long employeId, CancellationToken ct = default) => throw new NotSupportedException();
        public Task<IReadOnlyList<ComplementCentral>> ComplementsAsync(string adresse, CancellationToken ct = default) => throw new NotSupportedException();
        public Task<ResultatReponseCentral> RepondreComplementAsync(string adresse, long complementId, bool confirme, string? motif, IReadOnlyList<LigneReponseCentrale>? lignes,
            long employeId, CancellationToken ct = default) => throw new NotSupportedException();
        public Task<ActivationLueCentrale> LireActivationAsync(string adresse, string jeton, long employeId, CancellationToken ct = default) => throw new NotSupportedException();
        public Task<ResultatActivationCentral> ConfirmerActivationAsync(string adresse, string jeton, long employeId, CancellationToken ct = default) => throw new NotSupportedException();
        public Task<IReadOnlyList<string>> OrdresEffacementAsync(string adresse, CancellationToken ct = default) => throw new NotSupportedException();
        public Task<string> AccuserEffacementAsync(string adresse, string dossierId, CancellationToken ct = default) => throw new NotSupportedException();
    }

    private sealed class FileRetraits : IRetraitsQaribDepot
    {
        public List<RetraitAEnvoyer> Lignes { get; } = [];
        public List<(long Id, string Resultat)> Envoyes { get; } = [];
        public List<(long Id, string Motif)> Echecs { get; } = [];
        public Task<IReadOnlyList<RetraitAEnvoyer>> ListerAEnvoyerAsync(int max, CancellationToken ct = default) =>
            Task.FromResult<IReadOnlyList<RetraitAEnvoyer>>(Lignes.Where(l => Envoyes.All(e => e.Id != l.Id)).Take(max).ToList());
        public Task MarquerEnvoyeAsync(long id, string resultat, CancellationToken ct = default) { Envoyes.Add((id, resultat)); return Task.CompletedTask; }
        public Task NoterEchecAsync(long id, string motif, CancellationToken ct = default) { Echecs.Add((id, motif)); return Task.CompletedTask; }
        public Task<int> CompterAEnvoyerAsync(CancellationToken ct = default) => Task.FromResult(Lignes.Count - Envoyes.Count);
    }

    private sealed class Monde
    {
        public Central Central { get; } = new();
        public Classes Classes { get; } = new();
        public JournalEspion Journal { get; } = new();
        public Certificat Certificat { get; } = new();
        public Horloge Horloge { get; } = new();
        public Droits Droits { get; } = new();
        public Dictionary<string, int> AppelsDepot { get; } = [];
        public PrixRetraitsQaribEnMemoire Prix { get; }
        public IQaribDepot Depot { get; }
        public IEnvoiSyncDepot Sync { get; }
        public Monde(bool synchro = true, bool actif = true, bool accord = true)
        {
            Prix = new PrixRetraitsQaribEnMemoire(Horloge);
            var d = DispatchProxy.Create<IQaribDepot, DepotReglage>();
            ((DepotReglage)(object)d).Reglage = new ReglageQarib(actif, 1440, null, accord, 3, Maintenant, "Titulaire", null);
            Depot = d;
            var s = DispatchProxy.Create<IEnvoiSyncDepot, ReseauxDuPosteTests.DepotParametres>();
            ((ReseauxDuPosteTests.DepotParametres)(object)s).Parametres = new ParametresEnvoiSync(synchro, Officine, 1, ContratSync.VersionV1, 0, 0,
                "https://central.exemple:5090", DateTime.UtcNow.AddDays(-1), null, null, null, null, "filtres", false, 0, 0);
            Sync = s;
        }
        public OuvrirRetraitQarib Ouvrir() => new(Depot, Classes, Sync, Certificat, Central, Droits, Horloge, Journal, Prix);
        public RattraperRetraitsQarib Rattraper(FileRetraits f) => new(f, Sync, Certificat, Central, Horloge);
    }

    // ---------------------------------------------------------------- Forme du code

    [Theory]
    [InlineData("ABCD2345", "ABCD2345")]
    [InlineData("abcd-2345", "ABCD2345")]
    [InlineData("  ab cd 23 45 ", "ABCD2345")]
    [InlineData("0O1IL234", "00111234")]   // O devient 0, I et L deviennent 1 (comme au central)
    [InlineData("12345678", "12345678")]
    public void Le_code_est_normalise_comme_au_central(string saisie, string attendu) => Assert.Equal(attendu, RegleRetraitQarib.NormaliserCode(saisie));

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("ABCD234")]          // 7 caractères
    [InlineData("ABCD23456")]        // 9 caractères
    [InlineData("ABCDU234")]         // U exclu de l'alphabet
    [InlineData("ABCD 23#5")]
    [InlineData("QARIB-ACT: abcdefghijklmnopqrstuv")]   // QR d'activation : jamais pris pour un code de retrait
    [InlineData("DOLIPRANE")]
    public void Un_texte_qui_n_a_pas_la_forme_d_un_code_n_est_jamais_envoye(string? saisie) => Assert.Null(RegleRetraitQarib.NormaliserCode(saisie));

    [Fact]
    public void Reservation_reference_et_statuts_finaux()
    {
        Assert.True(RegleRetraitQarib.ReservationIdValide(Reservation));
        Assert.False(RegleRetraitQarib.ReservationIdValide("pas-un-guid"));
        Assert.False(RegleRetraitQarib.ReservationIdValide(null));
        Assert.True(RegleRetraitQarib.ReferenceValide("T-000123"));
        Assert.False(RegleRetraitQarib.ReferenceValide("T 000123"));
        Assert.False(RegleRetraitQarib.ReferenceValide(new string('A', 65)));
        Assert.All(new[] { "ok", "deja", "inconnu", "expiree", "annulee", "format" }, s => Assert.True(RegleRetraitQarib.StatutFinal(s)));
        Assert.False(RegleRetraitQarib.StatutFinal("limite"));
        Assert.False(RegleRetraitQarib.StatutFinal("quelque_chose"));
    }

    // ---------------------------------------------------------------- Ouverture

    [Fact]
    public async Task Un_code_valide_ouvre_la_reservation_avec_les_produits_et_les_prix_annonces()
    {
        var m = new Monde();
        var r = await m.Ouvrir().ExecuterAsync(CodeSaisi, Vendeuse);
        Assert.Equal(ResultatOuvertureRetrait.Ok, r.Statut);
        Assert.Equal(["ABCD2345"], m.Central.CodesRecus);   // le central reçoit le code normalisé
        var t = r.Retrait!;
        Assert.Equal((Reservation, "Fatima", Maintenant.AddHours(3)), (t.ReservationId, t.Prenom, t.ExpireLeUtc));
        Assert.Equal([(1, 1L, "DOLIPRANE 1000 mg", 2, 250.00m), (2, 2L, "AMOXICILLINE 500 mg", 1, 480.00m)],
            t.Lignes.Select(l => (l.Ligne, l.ProduitId, l.Nom, l.Quantite, l.Prix)).ToArray());   // dans l'ordre des lignes
    }

    [Fact]
    public async Task Les_prix_annonces_sont_retenus_par_le_serveur_a_l_ouverture_et_relus_sans_le_poste()
    {
        var m = new Monde();
        Assert.Null(m.Prix.Lire(Reservation));
        await m.Ouvrir().ExecuterAsync(CodeSaisi, Vendeuse);
        var prix = m.Prix.Lire(Reservation)!;
        Assert.Equal((480.00m, 1), prix[2]);
        Assert.Equal((250.00m, 2), prix[1]);
        Assert.Null(m.Prix.Lire("00000000-0000-0000-0000-000000000000"));
    }

    [Fact]
    public async Task Un_refus_du_central_ne_retient_aucun_prix()
    {
        var m = new Monde();
        m.Central.Reponse = new RetraitOuvertCentral("expiree", null, null, null, null, []);
        await m.Ouvrir().ExecuterAsync(CodeSaisi, Vendeuse);
        Assert.Null(m.Prix.Lire(Reservation));
    }

    [Fact]
    public void Un_produit_sur_deux_lignes_garde_le_prix_annonce_le_plus_eleve_et_les_quantites_additionnees()
    {
        var registre = new PrixRetraitsQaribEnMemoire(new Horloge());
        registre.Retenir(Reservation, [new(1, 7, "A", 1, 100m), new(2, 7, "A", 2, 120m)], Maintenant.AddHours(1));
        Assert.Equal((120m, 3), registre.Lire(Reservation)![7]);
    }

    [Fact]
    public void Une_entree_est_oubliee_un_jour_apres_la_fin_de_la_reservation()
    {
        var registre = new PrixRetraitsQaribEnMemoire(new Horloge());
        registre.Retenir(Reservation, [new(1, 7, "A", 1, 100m)], Maintenant.AddHours(-25));
        Assert.Null(registre.Lire(Reservation));
    }

    [Fact]
    public async Task Le_code_n_est_jamais_journalise_ni_garde()
    {
        var m = new Monde();
        await m.Ouvrir().ExecuterAsync(CodeSaisi, Vendeuse);
        var (action, details) = Assert.Single(m.Journal.Entrees);
        Assert.Equal(OuvrirRetraitQarib.Action, action);
        var texte = string.Join('|', details.Select(d => $"{d.Key}={d.Value}"));
        Assert.DoesNotContain("ABCD", texte, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("2345", texte);
        Assert.DoesNotContain("Fatima", texte);   // ni prénom ni produit
        Assert.Equal([Reservation, 2], [details["reservation"], details["lignes"]]);
    }

    [Fact]
    public async Task Sans_le_droit_patients_retirer_rien_n_est_envoye_au_central()
    {
        var m = new Monde();
        var e = await Assert.ThrowsAsync<DroitRefuseException>(() => m.Ouvrir().ExecuterAsync(CodeSaisi, SansDroit));
        Assert.Equal(Permissions.PatientsRetirer, e.Permission);
        Assert.Empty(m.Central.CodesRecus);
    }

    [Theory]
    [InlineData(false, true)]
    [InlineData(true, false)]
    public async Task Service_inactif_ou_sans_accord_du_titulaire_le_retrait_est_refuse_sans_appel(bool actif, bool accord)
    {
        var m = new Monde(actif: actif, accord: accord);
        var r = await m.Ouvrir().ExecuterAsync(CodeSaisi, Vendeuse);
        Assert.Equal((ResultatOuvertureRetrait.Inactif, OuvrirRetraitQarib.MessageInactif), (r.Statut, r.Message));
        Assert.Empty(m.Central.CodesRecus);
    }

    [Fact]
    public async Task Un_texte_qui_n_est_pas_un_code_est_refuse_sans_appel_au_central()
    {
        var m = new Monde();
        var r = await m.Ouvrir().ExecuterAsync("ANTIBIOU", Vendeuse);   // la lettre U n'existe pas dans l'alphabet des codes
        Assert.Equal((ResultatOuvertureRetrait.Format, OuvrirRetraitQarib.MessageFormat), (r.Statut, r.Message));
        Assert.Empty(m.Central.CodesRecus);
    }

    [Theory]
    [InlineData("inconnu", ResultatOuvertureRetrait.Inconnu, "Code de retrait inconnu : vérifiez-le et ressaisissez-le.")]
    [InlineData("autre_officine", ResultatOuvertureRetrait.AutreOfficine, "Ce code correspond à une réservation d'une autre officine.")]
    [InlineData("deja_retiree", ResultatOuvertureRetrait.DejaRetiree, "Cette réservation a déjà été retirée.")]
    [InlineData("expiree", ResultatOuvertureRetrait.Expiree, "Cette réservation a expiré.")]
    [InlineData("annulee", ResultatOuvertureRetrait.Annulee, "Cette réservation a été annulée par le patient.")]
    [InlineData("limite", ResultatOuvertureRetrait.Limite, "Trop de codes erronés en peu de temps : réessayez dans quelques minutes.")]
    public async Task Chaque_refus_du_central_a_son_message_clair_sans_donnee_du_patient(string statutCentral, string statut, string message)
    {
        var m = new Monde();
        m.Central.Reponse = new RetraitOuvertCentral(statutCentral, null, null, null, null, []);
        var r = await m.Ouvrir().ExecuterAsync(CodeSaisi, Vendeuse);
        Assert.Equal((statut, message, (RetraitOuvert?)null), (r.Statut, r.Message, r.Retrait));
        Assert.Empty(m.Journal.Entrees);   // rien n'est journalisé pour un refus : pas de code, pas de réservation
        Assert.DoesNotContain("ABCD", r.Message, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task Central_injoignable_message_clair_et_aucune_ecriture()
    {
        var m = new Monde();
        m.Central.Panne = new HttpRequestException("pas de réseau");
        var r = await m.Ouvrir().ExecuterAsync(CodeSaisi, Vendeuse);
        Assert.Equal((ResultatOuvertureRetrait.CentralIndisponible, CentralVitrine.MessageInjoignable), (r.Statut, r.Message));
        Assert.Empty(m.Journal.Entrees);
    }

    [Fact]
    public async Task Synchronisation_non_activee_le_retrait_est_indisponible_sans_appel()
    {
        var m = new Monde(synchro: false);
        var r = await m.Ouvrir().ExecuterAsync(CodeSaisi, Vendeuse);
        Assert.Equal((ResultatOuvertureRetrait.CentralIndisponible, CentralVitrine.MessageNonActivee), (r.Statut, r.Message));
        Assert.Empty(m.Central.CodesRecus);
    }

    [Theory]
    [InlineData(4)]   // psychotrope
    [InlineData(5)]   // produit sensible
    public async Task Un_produit_psychotrope_ou_sensible_dans_une_reservation_refuse_le_retrait_par_code(long produit)
    {
        var m = new Monde();
        m.Central.Reponse = Central.Ok(new LigneRetraitCentrale(1, 1, 1, 250m), new LigneRetraitCentrale(2, produit, 1, 900m));
        var r = await m.Ouvrir().ExecuterAsync(CodeSaisi, Vendeuse);
        Assert.Equal((ResultatOuvertureRetrait.Psychotrope, OuvrirRetraitQarib.MessagePsychotrope, (RetraitOuvert?)null), (r.Statut, r.Message, r.Retrait));
        Assert.Empty(m.Journal.Entrees);
    }

    [Fact]
    public async Task Un_produit_absent_du_catalogue_refuse_le_retrait_par_code()
    {
        var m = new Monde();
        m.Central.Reponse = Central.Ok(new LigneRetraitCentrale(1, 99, 1, 100m));
        var r = await m.Ouvrir().ExecuterAsync(CodeSaisi, Vendeuse);
        Assert.Equal((ResultatOuvertureRetrait.ProduitInconnu, OuvrirRetraitQarib.MessageProduitInconnu), (r.Statut, r.Message));
    }

    [Fact]
    public async Task Une_reponse_incomplete_du_central_est_une_erreur_et_non_un_retrait()
    {
        var m = new Monde();
        m.Central.Reponse = new RetraitOuvertCentral("ok", "pas-un-guid", null, "Fatima", Maintenant.AddHours(1), [new(1, 1, 1, 250m)]);
        await Assert.ThrowsAsync<ServeurCentralException>(() => m.Ouvrir().ExecuterAsync(CodeSaisi, Vendeuse));
        m.Central.Reponse = new RetraitOuvertCentral("ok", Reservation, null, "Fatima", Maintenant.AddHours(1), []);
        await Assert.ThrowsAsync<ServeurCentralException>(() => m.Ouvrir().ExecuterAsync(CodeSaisi, Vendeuse));
    }

    [Fact]
    public async Task Un_prenom_douteux_n_est_pas_affiche()
    {
        var m = new Monde();
        m.Central.Reponse = new RetraitOuvertCentral("ok", Reservation, null, "<script>", Maintenant.AddHours(1), [new(1, 1, 1, 250m)]);
        var r = await m.Ouvrir().ExecuterAsync(CodeSaisi, Vendeuse);
        Assert.Null(r.Retrait!.Prenom);
    }

    // ---------------------------------------------------------------- Rattrapage de l'encaissement

    private static RetraitAEnvoyer Ligne(long id, string reference = "T-000123", string reservation = Reservation) => new(id, reservation, reference, Vendeuse, 0);

    [Fact]
    public async Task Apres_l_encaissement_le_central_est_prevenu_avec_la_reference_de_la_vente_et_l_employe()
    {
        var m = new Monde();
        var f = new FileRetraits();
        f.Lignes.Add(Ligne(1));
        var n = await m.Rattraper(f).ExecuterAsync();
        Assert.Equal(1, n);
        Assert.Equal([(Reservation, "T-000123", Vendeuse)], m.Central.Consommations);
        Assert.Equal([(1L, "ok")], f.Envoyes);
        Assert.Empty(f.Echecs);
    }

    [Fact]
    public async Task Central_injoignable_a_l_encaissement_la_ligne_reste_en_file_puis_part_au_passage_suivant()
    {
        var m = new Monde();
        var f = new FileRetraits();
        f.Lignes.AddRange([Ligne(1), Ligne(2, "T-000124")]);
        m.Central.Panne = new HttpRequestException("pas de réseau");
        Assert.Equal(0, await m.Rattraper(f).ExecuterAsync());
        Assert.Empty(f.Envoyes);
        Assert.Equal([(1L, CentralVitrine.Injoignable)], f.Echecs);   // on n'insiste pas sur la suivante
        Assert.Equal(2, await f.CompterAEnvoyerAsync());

        m.Central.Panne = null;
        Assert.Equal(2, await m.Rattraper(f).ExecuterAsync());
        Assert.Equal([1L, 2L], f.Envoyes.Select(e => e.Id).ToArray());
        Assert.Equal(0, await f.CompterAEnvoyerAsync());
    }

    [Theory]
    [InlineData("deja")]
    [InlineData("expiree")]
    [InlineData("annulee")]
    [InlineData("inconnu")]
    public async Task Une_reponse_finale_du_central_met_fin_au_rattrapage_la_vente_etant_faite(string statut)
    {
        var m = new Monde();
        var f = new FileRetraits();
        f.Lignes.Add(Ligne(1));
        m.Central.StatutConsommer = statut;
        Assert.Equal(1, await m.Rattraper(f).ExecuterAsync());
        Assert.Equal([(1L, statut)], f.Envoyes);
    }

    [Fact]
    public async Task Une_reponse_inattendue_laisse_la_ligne_en_file()
    {
        var m = new Monde();
        var f = new FileRetraits();
        f.Lignes.Add(Ligne(1));
        m.Central.StatutConsommer = "limite";
        Assert.Equal(0, await m.Rattraper(f).ExecuterAsync());
        Assert.Empty(f.Envoyes);
        Assert.Equal([(1L, "reponse_inattendue")], f.Echecs);
    }

    [Fact]
    public async Task Une_ligne_de_file_mal_formee_est_cloturee_sans_appel_au_central()
    {
        var m = new Monde();
        var f = new FileRetraits();
        f.Lignes.AddRange([Ligne(1, reservation: "pas-un-guid"), Ligne(2, reference: "ref invalide")]);
        Assert.Equal(0, await m.Rattraper(f).ExecuterAsync());
        Assert.Empty(m.Central.Consommations);
        Assert.Equal([(1L, "format"), (2L, "format")], f.Envoyes);
    }

    [Fact]
    public async Task Synchronisation_non_activee_rien_n_est_envoye_ni_perdu()
    {
        var m = new Monde(synchro: false);
        var f = new FileRetraits();
        f.Lignes.Add(Ligne(1));
        Assert.Equal(0, await m.Rattraper(f).ExecuterAsync());
        Assert.Empty(m.Central.Consommations);
        Assert.Equal(1, await f.CompterAEnvoyerAsync());
    }

    [Fact]
    public async Task File_vide_aucun_appel_au_central()
    {
        var m = new Monde();
        Assert.Equal(0, await m.Rattraper(new FileRetraits()).ExecuterAsync());
        Assert.Empty(m.Central.Consommations);
    }
}
