using System.Security.Cryptography;
using Pharma.Application.Offre;
using Pharma.Editeur;

namespace Pharma.Application.Tests;

/// <summary>
/// Code d'activation obligatoire (décision du titulaire du 2026-12-12, script 240) : sans code version 2 lié à ce serveur, 30 jours d'essai
/// depuis l'installation, puis lecture seule ; délai de grâce de 15 jours gardé ; début de l'essai gardé dans la base et hors base (le plus
/// ancien compte) ; jour effectif (reculer l'horloge ne prolonge rien) ; contrôle inactif tant qu'aucune clé de l'éditeur n'est compilée.
/// Vaut de la même façon pour une officine passée de la version légère au logiciel complet (aucun chemin à part).
/// </summary>
public class OffreEssaiTests
{
    private static readonly Guid Officine = Guid.Parse("6c1d2e3f-4a5b-4c6d-8e7f-901a2b3c4d5e");
    private const string Nif = "000116009876543";
    private static readonly DateOnly Aujourdhui = new(2026, 12, 13);
    private static readonly ECDsa Cle = ECDsa.Create(ECCurve.NamedCurves.nistP256);
    private static byte[] Publique => Cle.ExportSubjectPublicKeyInfo();
    private static readonly ECDsa CleDeCeServeur = ECDsa.Create(ECCurve.NamedCurves.nistP256);
    private static string EmpreinteLocale => EmpreinteServeur.Calculer(CleDeCeServeur.ExportSubjectPublicKeyInfo());

    private sealed class Depot : IActivationsOffreDepot
    {
        public List<ActivationEnregistree> Lignes { get; } = [];
        public DateTime? Debut { get; set; }
        public List<DateOnly> LecturesSeules { get; } = [];
        public List<long> Refus { get; } = [];
        public DateTime? Fiscale { get; set; }

        public Task<IdentiteOffre> IdentiteAsync(CancellationToken ct = default) => Task.FromResult(new IdentiteOffre(Officine, Nif));
        public Task<IReadOnlyList<ActivationEnregistree>> ListerAsync(CancellationToken ct = default) =>
            Task.FromResult<IReadOnlyList<ActivationEnregistree>>(Lignes.OrderByDescending(l => l.EmiseLeUtc).ToList());
        public Task<bool> AjouterAsync(string code, DateTime emiseLeUtc, string source, long? saisiePar, Guid? ordreCentral, CancellationToken ct = default)
        {
            Lignes.Add(new ActivationEnregistree(Lignes.Count + 1, code, emiseLeUtc, source, DateTime.UtcNow, null, ordreCentral, null, null));
            return Task.FromResult(true);
        }
        public Task<bool> SignalerRefusAsync(long id, string motif, CancellationToken ct = default)
        {
            if (Refus.Contains(id)) return Task.FromResult(false);
            Refus.Add(id);
            return Task.FromResult(true);
        }
        public Task<bool> RappelNoteAsync(string etape, DateOnly fin, CancellationToken ct = default) => Task.FromResult(false);
        public Task<bool> NoterRappelAsync(string etape, DateOnly fin, CancellationToken ct = default) => Task.FromResult(true);
        public Task<DateTime?> DerniereDateFiscaleAsync(CancellationToken ct = default) => Task.FromResult(Fiscale);
        public Task<bool> SignalerHorlogeReculeeAsync(DateTime plancherUtc, DateTime serveurUtc, CancellationToken ct = default) => Task.FromResult(true);
        public Task<bool> SignalerHorlogeAvanceAsync(DateTime plancherUtc, DateTime serveurUtc, CancellationToken ct = default) => Task.FromResult(true);
        public Task<bool> LeverRefusAsync(long id, CancellationToken ct = default) => Task.FromResult(false);
        public Task<DateTime?> DebutEssaiAsync(CancellationToken ct = default) => Task.FromResult(Debut);
        public Task<bool> SignalerLectureSeuleAsync(DateOnly finEssai, CancellationToken ct = default)
        {
            if (LecturesSeules.Contains(finEssai)) return Task.FromResult(false);
            LecturesSeules.Add(finEssai);
            return Task.FromResult(true);
        }
    }

    /// <summary>Fichier de la date plancher en mémoire : seul le début de l'essai et la date plancher comptent ici.</summary>
    private sealed class Fichier : IDatePlancherFichier
    {
        public DateTime? Plancher { get; set; }
        public DateTime? Debut { get; set; }
        public DateTime? Lire() => Plancher;
        public void Ecrire(DateTime utc) => Plancher = utc;
        public DateTime? LireCentrale() => null;
        public void NoterCentrale(DateTime utc) { }
        public DateTime? LireDebutEssai() => Debut;
        public void NoterDebutEssai(DateTime utc)
        {
            if (Debut is null || utc < Debut) Debut = utc;
        }
    }

    private sealed class Serveur(ECDsa? cle) : ICleServeur
    {
        public byte[]? ClePublique() => cle?.ExportSubjectPublicKeyInfo();
        public byte[]? Signer(byte[] donnees) => cle?.SignData(donnees, HashAlgorithmName.SHA256, DSASignatureFormat.IeeeP1363FixedFieldConcatenation);
    }

    private static DateTime Midi(DateOnly jour) => jour.ToDateTime(new TimeOnly(12, 0), DateTimeKind.Utc);

    private static string Code(string[]? serveurs, DateOnly? fin = null) =>
        Program.Signer(new ActivationOffre(Officine, Nif, new DateTime(2026, 12, 1, 8, 0, 0, DateTimeKind.Utc), ["A"], 5, 0, fin, false, serveurs), Cle);

    private static OffreCourante Offre(Depot d, DateOnly jour, Fichier? f = null, ECDsa? cleServeur = null, IReadOnlyList<byte[]>? cles = null) =>
        new(d, new HorlogeFixe(jour), cles ?? [Publique], cleServeur: new Serveur(cleServeur ?? CleDeCeServeur), plancher: f);

    [Fact]
    public async Task Sans_code_l_essai_compte_trente_jours_depuis_l_installation_puis_lecture_seule()
    {
        var d = new Depot { Debut = Midi(Aujourdhui) };
        var e = await Offre(d, Aujourdhui).LireAsync();
        Assert.Equal((false, 30, Aujourdhui), (e.LectureSeule, e.EssaiJoursRestants, e.DebutEssai));
        Assert.Equal(OffreCourante.MessageEssai(30, Aujourdhui.AddDays(30)), e.AlerteEssai);
        Assert.Contains("30 jour(s) restant(s)", e.AlerteEssai);
        Assert.Null(e.Alerte);   // le message général « Aucune activation » est remplacé par celui de l'essai

        var dernier = await Offre(d, Aujourdhui.AddDays(29)).LireAsync();
        Assert.Equal((false, 1), (dernier.LectureSeule, dernier.EssaiJoursRestants));

        var fini = await Offre(d, Aujourdhui.AddDays(30)).LireAsync();
        Assert.True(fini.LectureSeule);
        Assert.Null(fini.EssaiJoursRestants);
        Assert.Equal(OffreCourante.MessageLectureSeule(Aujourdhui.AddDays(30)), fini.AlerteEssai);
        Assert.Contains("lecture seule", fini.AlerteEssai);
        Assert.Equal(EtatsOffre.Base, fini.Etat);
        // Une seule ligne au journal pour une même fin d'essai
        await Offre(d, Aujourdhui.AddDays(31)).LireAsync();
        Assert.Equal([Aujourdhui.AddDays(30)], d.LecturesSeules);
    }

    [Fact]
    public async Task Un_code_lie_a_ce_serveur_leve_l_essai_et_la_lecture_seule()
    {
        var d = new Depot { Debut = Midi(Aujourdhui.AddDays(-200)) };
        await d.AjouterAsync(Code([EmpreinteLocale]), new DateTime(2026, 12, 1, 8, 0, 0, DateTimeKind.Utc), "code", 1, null);
        var e = await Offre(d, Aujourdhui).LireAsync();
        Assert.Equal((EtatsOffre.Active, true, false, (int?)null, (string?)null), (e.Etat, e.CodeLie, e.LectureSeule, e.EssaiJoursRestants, e.AlerteEssai));
        Assert.Empty(d.LecturesSeules);
    }

    [Fact]
    public async Task Un_code_version_1_non_lie_au_serveur_ne_suffit_pas()
    {
        var d = new Depot { Debut = Midi(Aujourdhui.AddDays(-40)) };
        await d.AjouterAsync(Code(null), new DateTime(2026, 12, 1, 8, 0, 0, DateTimeKind.Utc), "code", 1, null);
        var e = await Offre(d, Aujourdhui).LireAsync();
        Assert.Equal((EtatsOffre.Active, false, true), (e.Etat, e.CodeLie, e.LectureSeule));
    }

    [Fact]
    public async Task Le_delai_de_grace_du_changement_de_serveur_est_garde()
    {
        // Code lié à un AUTRE serveur (base restaurée sur un PC neuf) : 15 jours de grâce, écriture permise, puis lecture seule (essai passé)
        var autre = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        var d = new Depot { Debut = Midi(Aujourdhui.AddDays(-200)) };
        await d.AjouterAsync(Code([EmpreinteServeur.Calculer(autre.ExportSubjectPublicKeyInfo())]), new DateTime(2026, 12, 1, 8, 0, 0, DateTimeKind.Utc), "code", 1, null);
        var grace = await Offre(d, Aujourdhui).LireAsync();
        Assert.Equal((EtatsOffre.Grace, false), (grace.Etat, grace.LectureSeule));
        d.Lignes[0] = d.Lignes[0] with { RefuseeLeUtc = Midi(Aujourdhui.AddDays(-16)) };
        var apres = await Offre(d, Aujourdhui).LireAsync();
        Assert.True(apres.LectureSeule);
    }

    [Fact]
    public async Task Une_offre_echue_apres_sa_grace_ramene_a_l_essai_compte_depuis_l_installation()
    {
        var d = new Depot { Debut = Midi(Aujourdhui.AddDays(-400)) };
        await d.AjouterAsync(Code([EmpreinteLocale], fin: Aujourdhui.AddDays(-10)), new DateTime(2026, 12, 1, 8, 0, 0, DateTimeKind.Utc), "code", 1, null);
        Assert.Equal((EtatsOffre.Grace, false), (await Offre(d, Aujourdhui).LireAsync()) is var g ? (g.Etat, g.LectureSeule) : default);
        Assert.True((await Offre(d, Aujourdhui.AddDays(6)).LireAsync()).LectureSeule);
    }

    [Fact]
    public async Task Sans_cle_de_l_editeur_dans_le_programme_le_controle_est_inactif()
    {
        var d = new Depot { Debut = Midi(Aujourdhui.AddDays(-400)) };
        var o = Offre(d, Aujourdhui, cles: []);
        Assert.False(o.CodeObligatoire);
        var e = await o.LireAsync();
        Assert.Equal((EtatsOffre.Base, false, (string?)null, (DateOnly?)null), (e.Etat, e.LectureSeule, e.AlerteEssai, e.DebutEssai));
        Assert.Equal(OffreCourante.MessageAucuneActivation, e.Alerte);
    }

    [Fact]
    public async Task Le_debut_le_plus_ancien_compte_entre_la_base_et_le_fichier_du_serveur()
    {
        // Base recréée sur le même serveur (réinstallation) : son début est récent, le fichier garde l'ancien
        var f = new Fichier { Debut = Midi(Aujourdhui.AddDays(-45)) };
        var d = new Depot { Debut = Midi(Aujourdhui) };
        Assert.True((await Offre(d, Aujourdhui, f).LireAsync()).LectureSeule);
        Assert.Equal(Midi(Aujourdhui.AddDays(-45)), f.Debut);

        // Fichier effacé : la base garde son début, et le fichier le reprend
        var neuf = new Fichier();
        var d2 = new Depot { Debut = Midi(Aujourdhui.AddDays(-5)) };
        Assert.Equal(25, (await Offre(d2, Aujourdhui, neuf).LireAsync()).EssaiJoursRestants);
        Assert.Equal(Midi(Aujourdhui.AddDays(-5)), neuf.Debut);

        // Rien de connu (script 240 non passé, fichier absent) : l'essai commence aujourd'hui et le fichier le note
        var vide = new Fichier();
        Assert.Equal(30, (await Offre(new Depot(), Aujourdhui, vide).LireAsync()).EssaiJoursRestants);
        Assert.NotNull(vide.Debut);
    }

    [Fact]
    public async Task Reculer_l_horloge_ne_prolonge_pas_l_essai()
    {
        // Date plancher (journal fiscal) 40 jours après l'installation, horloge remise au 5e jour : lecture seule quand même
        var d = new Depot { Debut = Midi(Aujourdhui), Fiscale = Midi(Aujourdhui.AddDays(40)) };
        var e = await Offre(d, Aujourdhui.AddDays(5), new Fichier()).LireAsync();
        Assert.True(e.LectureSeule);

        // Début noté sous une horloge en avance (dans le futur) : il ne prolonge rien, l'essai part au plus tard du jour effectif
        var futur = new Depot { Debut = Midi(Aujourdhui.AddDays(60)) };
        Assert.Equal(30, (await Offre(futur, Aujourdhui).LireAsync()).EssaiJoursRestants);
    }
}
