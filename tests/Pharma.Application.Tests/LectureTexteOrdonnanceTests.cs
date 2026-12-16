using Pharma.Application.Ordonnances;
using Pharma.Domain.Catalogue;
using Pharma.Domain.Ventes;
using Pharma.Shared;

namespace Pharma.Application.Tests;

/// <summary>Catalogue factice : le premier mot envoyé doit commencer comme le nom du produit (5 premières lettres).</summary>
internal sealed class CataloguePremierMot(params string[] noms) : IRapprochementCatalogue
{
    public List<string> Recus { get; } = [];

    public Task<IReadOnlyList<ProduitCandidat>> RapprocherAsync(string texte, int limite, double scoreMinimal, CancellationToken ct = default)
    {
        Recus.Add(texte);
        var premier = texte.Split(' ', StringSplitOptions.RemoveEmptyEntries).FirstOrDefault()?.ToUpperInvariant() ?? "";
        IReadOnlyList<ProduitCandidat> r = noms.Select((n, i) => (n, i))
            .Where(x => premier.Length >= 4 && x.n.StartsWith(premier[..Math.Min(5, premier.Length)], StringComparison.OrdinalIgnoreCase))
            .Select(x => new ProduitCandidat(x.i + 1, x.n, null, null, null, 100, 0, ClasseReglementaire.Libre, 0.9)).ToList();
        return Task.FromResult(r);
    }
}

/// <summary>
/// Lecture d'une ordonnance photographiée (2026-12-16) : rangées remises en ordre par le poste (deux lectures de l'OCR de Windows) sur une
/// ordonnance de 10 médicaments (fautes d'OCR gardées : « ICP », « IOOOMG », « N06 », « rnow. », « mots »), en-tête, médecin, patient et
/// coordonnées remplacés par des textes fictifs. Avant : 16 produits proposés, dont 6 tirés de l'en-tête (« CABINET MEDICAL » donnait MEDICAINE).
/// </summary>
public class LectureTexteOrdonnanceTests
{
    private static readonly string[] Catalogue =
    [
        "EXFORGE", "FLUDEX", "CRESTOR", "DEBRIDAT", "ESOPROTON", "ASPEC", "VOLTARENE", "GLUCOPHAGE", "DOLYC", "BANDELETTES",
        "MEDICAINE", "CONSULTA", "ECHODOPPLER", "VILLEFICTIVE"
    ];

    private static readonly string[] Rangees =
    [
        "CABINET MEDICAI- se ISE EN CARDIOLOGIE '5t=òG",
        "Dr B.FICTIF Le: 12/12/2026",
        "Medec.n spécialiste en",
        "CONSUL TATIONS Nom: TESTNOM énom: Amina",
        "ECHOI>OPPIYR -z ANAge:",
        "ECG - HOLTVR ECG • MAPA",
        "ORDONNANCE",
        "EXFORGE 5MG/80MG MG QSP 3 rnow.",
        "NC2 FLUDEX 1,5MG MG QSP 3 rnojs",
        "ICP]) SOIR",          // seconde lecture, qui prolonge « SOIR » de la première (2026-12-16)
        "CRESTOR 20 QSP 3 mois",
        "ICP/J SOIR",
        "DEBRIDAT 200MG MG 2 Boite(s)",
        "ESOPROTON 30MG MG 2 Boite(s)",
        "N06 ASPEC 100MG MG QSP 3 mois",
        "ICP/J MIDI",
        "VOLTARENE EMULGEL 10/0 2 Boite(s)",
        "lapp*/j soir",
        "GLUCOPHAGE 850 850 MG QSP 3 mots",
        "ICP 3'/J",
        "N09 DOLYC IOOOMG MG 4 Boite(s)",
        "ICP 2*/J",
        "N010 BANDELETTES REACTIVES POUR L QSP 3 mois",
        "ITEsr 3*/J",
        "m",
        "En face de la poste - Villefictive W , w WILAYAFICTIVE",
        "Mob' 0000 00 00 d 'FFI F"
    ];

    [Fact]
    public async Task Dix_medicaments_sans_en_tete_ni_pied()
    {
        var catalogue = new CataloguePremierMot(Catalogue);
        var r = await new AnalyserOrdonnance(catalogue).ExecuterAsync(Rangees);

        Assert.Equal(["EXFORGE", "FLUDEX", "CRESTOR", "DEBRIDAT", "ESOPROTON", "ASPEC", "VOLTARENE", "GLUCOPHAGE", "DOLYC", "BANDELETTES"],
            r.Lignes.Select(l => l.Candidats[0].NomCommercial));
        Assert.DoesNotContain(catalogue.Recus, t => t.Contains("CABINET") || t.Contains("CONSUL") || t.Contains("Villefictive") || t.Contains("ECHO"));
    }

    [Fact]
    public async Task Seul_le_nom_est_envoye_au_catalogue()
    {
        var catalogue = new CataloguePremierMot(Catalogue);
        await new AnalyserOrdonnance(catalogue).ExecuterAsync(Rangees);

        Assert.Contains("EXFORGE 5MG/80MG MG", catalogue.Recus);
        Assert.Contains("FLUDEX 1,5MG MG", catalogue.Recus);     // « NC2 » (N°2 mal lu) retiré
        Assert.Contains("DOLYC 1000MG MG", catalogue.Recus);     // « IOOOMG » corrigé
        Assert.Contains("BANDELETTES REACTIVES POUR L", catalogue.Recus);
    }

    [Fact]
    public async Task Duree_boites_et_posologie_de_chaque_medicament()
    {
        var r = await new AnalyserOrdonnance(new CataloguePremierMot(Catalogue)).ExecuterAsync(Rangees);
        var parNom = r.Lignes.ToDictionary(l => l.Candidats[0].NomCommercial);

        Assert.Equal(90, parNom["EXFORGE"].DureeJours);           // « QSP 3 rnow. »
        Assert.Equal(90, parNom["GLUCOPHAGE"].DureeJours);        // « QSP 3 mots »
        Assert.Equal(2, parNom["DEBRIDAT"].NombreBoites);
        Assert.Equal(4, parNom["DOLYC"].NombreBoites);
        Assert.Null(parNom["DEBRIDAT"].DureeJours);
        Assert.Equal(new PosologieChifa(1, "comprimé", 1), parNom["CRESTOR"].Posologie);      // « ICP/J SOIR » (rangée suivante)
        Assert.Equal(new PosologieChifa(1, "comprimé", 3), parNom["GLUCOPHAGE"].Posologie);   // « ICP 3'/J »
        Assert.Equal(new PosologieChifa(1, "comprimé", 2), parNom["DOLYC"].Posologie);
        Assert.Equal(new PosologieChifa(1, "application", 1), parNom["VOLTARENE"].Posologie); // « lapp*/j soir »
        Assert.Equal(new PosologieChifa(1, "comprimé", 1), parNom["FLUDEX"].Posologie);       // « ICP]) SOIR »
        Assert.Null(parNom["BANDELETTES"].Posologie);                                         // « ITEsr » illisible
    }

    [Fact]
    public async Task En_tete_date_medecin_et_patient()
    {
        var r = await new AnalyserOrdonnance(new CataloguePremierMot(Catalogue)).ExecuterAsync(Rangees);

        Assert.Equal(new EnteteLue(new DateOnly(2026, 12, 12), "FICTIF", "TESTNOM", "Amina"), r.Entete);
    }

    [Fact]
    public void En_tete_absent_rien_n_est_invente()
    {
        Assert.Equal(EnteteLue.Vide, LectureTexteOrdonnance.Entete(["EXFORGE 5MG/80MG", "QSP 3 mois"]));
    }

    [Theory]
    [InlineData("QSP 3 mois", 90)]
    [InlineData("QSP 1 mois", 30)]
    [InlineData("pendant 10 jours", 10)]
    [InlineData("QSP 2 semaines", 14)]
    [InlineData("1 cp matin et soir 7 jours", 7)]
    [InlineData("1CP 2*/J", null)]
    [InlineData("2 Boite(s)", null)]
    public void Duree_ecrite(string texte, int? jours) => Assert.Equal(jours, LectureTexteOrdonnance.Duree(texte));

    [Theory]
    [InlineData("1CP 2*/J", "1", "comprimé", 2)]
    [InlineData("1CP/J SOIR", "1", "comprimé", 1)]
    [InlineData("1 cp matin et soir", "1", "comprimé", 2)]
    [InlineData("2 gélules 3 fois par jour", "2", "gélule", 3)]
    [InlineData("1/2 cp 2/j", "0.5", "comprimé", 2)]
    [InlineData("1 sachet 3'/J", "1", "sachet", 3)]
    public void Posologie_ecrite(string texte, string parPrise, string unite, int prises) =>
        Assert.Equal(new PosologieChifa(decimal.Parse(parPrise, System.Globalization.CultureInfo.InvariantCulture), unite, prises),
            LectureTexteOrdonnance.Posologie(texte));

    /// <summary>Revue du 2026-12-16 : « 1 sup » faisait échouer toute l'analyse (unité absente de la table).</summary>
    [Theory]
    [InlineData("1 sup le soir", 1)]
    [InlineData("2 SUPO/J", 1)]
    public void Suppositoire_lu_sans_erreur(string texte, int prises) =>
        Assert.Equal("suppositoire", LectureTexteOrdonnance.Posologie(texte)?.Unite is { } u && prises > 0 ? u : null);

    /// <summary>Revue du 2026-12-16 : vrais médicaments pris pour l'en-tête.</summary>
    [Theory]
    [InlineData("SPECIAFOLDINE 5MG 1CP/J")]
    [InlineData("DOLIPRANE ENFANTS 1 sachet 3 fois par jour")]
    [InlineData("AMOXICILLINE pédiatrique 250MG")]
    [InlineData("1 cachet 3/J")]
    public void Medicament_non_pris_pour_l_en_tete(string texte) => Assert.False(LectureTexteOrdonnance.HorsMedicament(texte));

    [Theory]
    [InlineData("Médecin spécialiste en Cardiologie")]
    [InlineData("CONSULTATIONS ADULTES-ENFANTS")]
    [InlineData("CABINET MEDICAL SPECIALISE EN PEDIATRIE")]
    public void En_tete_toujours_ecarte(string texte) => Assert.True(LectureTexteOrdonnance.HorsMedicament(texte));

    /// <summary>Revue du 2026-12-16 : nom qui commence comme une unité (GELOX, AMPICILLINE…) pris pour une rangée de posologie.</summary>
    [Theory]
    [InlineData("GELOX 1 sachet 3 fois par jour")]
    [InlineData("AMPICILLINE 1G 2 fois par jour")]
    [InlineData("CASODEX 50MG 1CP/J")]
    [InlineData("INHIXA 4000 UI 1 inj/j")]
    public void Nom_comme_une_unite_reste_un_medicament(string texte) => Assert.False(LectureTexteOrdonnance.EstComplement(texte));

    [Theory]
    [InlineData("1 comprimé matin et soir")]
    [InlineData("2 sachets 3 fois par jour")]
    public void Rangee_de_posologie_seule(string texte) => Assert.True(LectureTexteOrdonnance.EstComplement(texte));

    /// <summary>Revue du 2026-12-16 : forme écrite avant le nom, retirée du nom envoyé au catalogue.</summary>
    [Theory]
    [InlineData("Sirop TOPLEXIL 1 cac 3/J", "TOPLEXIL")]
    [InlineData("Collyre STERDEX 1 gtt 3/J", "STERDEX")]
    [InlineData("Cp ASPEGIC 1000 1/J", "ASPEGIC 1000")]
    [InlineData("GEL", "GEL")]
    public void Forme_en_tete_retiree(string texte, string nom) =>
        Assert.Equal(nom, LectureTexteOrdonnance.Medicament(LectureTexteOrdonnance.Corriger(texte)).Nom);

    /// <summary>Seconde revue du 2026-12-16 : suite de nombres d'un dosage prise pour une date.</summary>
    [Fact]
    public void Dosage_en_fraction_n_est_pas_une_date() => Assert.False(LectureTexteOrdonnance.HorsMedicament("TRIPLIXAM 5/1.25/5 1cp/j"));

    /// <summary>Troisième revue du 2026-12-16 : triple dosage seul sur sa rangée (posologie sur la suivante), jamais une date.</summary>
    [Fact]
    public void Triple_dosage_seul_ni_ecarte_ni_date()
    {
        Assert.False(LectureTexteOrdonnance.HorsMedicament("TRIPLIXAM 5/1.25/5"));
        Assert.Null(LectureTexteOrdonnance.Entete(["TRIPLIXAM 5/1.25/5", "1cp/j QSP 3 mois"]).DatePrescription);
        Assert.Equal(new DateOnly(2026, 12, 14), LectureTexteOrdonnance.Entete(["Le 14/12/2026, Dr Fictif"]).DatePrescription);
    }

    /// <summary>Troisième revue du 2026-12-16 : dosage d'un sirop « 125MG/5ML », jamais 5 ml par prise.</summary>
    [Fact]
    public void Dosage_de_sirop_n_est_pas_une_posologie()
    {
        var texte = LectureTexteOrdonnance.Corriger("FLAGYL 125MG/5ML 1 cuil 3/j");
        Assert.Equal(new PosologieChifa(1, "cuillère", 3), LectureTexteOrdonnance.Posologie(texte));
        Assert.Contains("125MG/5ML", LectureTexteOrdonnance.Medicament(texte).Nom);
    }

    /// <summary>Troisième revue du 2026-12-16 : seuls « I » et « l » devant une unité de prise sont lus « 1 », et l'unité finit le mot.</summary>
    [Theory]
    [InlineData("LAMPRENE 50MG", "LAMPRENE 50MG")]
    [InlineData("IAMPRENE 50MG", "IAMPRENE 50MG")]
    [InlineData("ICP 3'/J", "1CP 3'/J")]
    [InlineData("lcomprimé le soir", "1comprimé le soir")]
    public void Un_lu_I_seulement_devant_une_unite(string texte, string attendu) => Assert.Equal(attendu, LectureTexteOrdonnance.Corriger(texte));

    [Fact]
    public void Date_de_naissance_jamais_date_de_prescription() =>
        Assert.Equal(new DateOnly(2026, 12, 14),
            LectureTexteOrdonnance.Entete(["Né le 03/05/2026", "Âge : 7 mois 12/11/2026", "Ville le 14/12/2026"]).DatePrescription);

    [Theory]
    [InlineData("2 BTE DOLIPRANE 1000MG 1CP 3*/J", "DOLIPRANE 1000MG", 2)]
    [InlineData("N°1: AUGMENTIN 1G", "AUGMENTIN 1G", null)]
    [InlineData("3: CRESTOR 20 QSP 3 mois", "CRESTOR 20", null)]
    public void Boites_ou_numero_avant_le_nom(string texte, string nom, int? boites)
    {
        var lu = LectureTexteOrdonnance.Medicament(LectureTexteOrdonnance.Corriger(texte));
        Assert.Equal((nom, boites), (lu.Nom, lu.Boites));
    }

    /// <summary>Rangées de posologie de la seconde lecture de l'ordonnance photographiée (2026-12-16), corrigées puis lues.</summary>
    [Theory]
    [InlineData("ICP]) SOIR", 1)]
    [InlineData("ICP 3'/J", 3)]
    public void Posologie_relue_sur_l_image_agrandie(string texte, int prises) =>
        Assert.Equal(new PosologieChifa(1, "comprimé", prises), LectureTexteOrdonnance.Posologie(LectureTexteOrdonnance.Corriger(texte)));

    [Theory]
    [InlineData("2*/J")]          // quantité par prise et unité absentes : au vendeur de compléter
    [InlineData("SOIR")]
    [InlineData("1 cp 40*/j")]    // invraisemblable
    public void Posologie_incomplete_non_proposee(string texte) => Assert.Null(LectureTexteOrdonnance.Posologie(texte));

    [Theory]
    [InlineData("CABINET MEDICAL SPECIALISE EN CARDIOLOGIE", true)]
    [InlineData("Medec.n spécialiste en", true)]
    [InlineData("Nom: TESTNOM", true)]
    [InlineData("Tél: 0000 00 00 00", true)]
    [InlineData("Ville le: 12/12/2026", true)]
    [InlineData("contact@exemple.dz", true)]
    [InlineData("NOMEGESTROL 2,5MG", false)]       // « nom » comparé en entier, pas en début de mot
    [InlineData("MEDICAINE 3% 30MG/ML", false)]
    [InlineData("GASTROPULGITE sachet", false)]
    [InlineData("EXFORGE 5MG/80MG MG QSP 3 mois", false)]
    public void En_tete_et_pied_reconnus(string texte, bool horsMedicament) =>
        Assert.Equal(horsMedicament, LectureTexteOrdonnance.HorsMedicament(texte));

    [Theory]
    [InlineData("ICP/J SOIR", "1CP/J SOIR")]
    [InlineData("lapp*/j soir", "1app*/j soir")]
    [InlineData("DOLYC IOOOMG MG", "DOLYC 1000MG MG")]
    [InlineData("ASPEC IOOMG", "ASPEC 100MG")]
    [InlineData("DEBRIDAT 200MG", "DEBRIDAT 200MG")]
    [InlineData("LOG 5MG", "LOG 5MG")]
    public void Erreurs_d_ocr_corrigees(string lu, string attendu) => Assert.Equal(attendu, LectureTexteOrdonnance.Corriger(lu));
}

/// <summary>Remise en rangées des lignes de l'OCR (colonne de droite rendue après celle de gauche).</summary>
public class RangeesOcrTests
{
    [Fact]
    public void Colonne_de_droite_remise_sur_la_rangee_de_son_medicament()
    {
        var lues = new List<LigneOcr>
        {
            new("EXFORGE 5MG/80MG", 170, 552, 180, 16),
            new("FLUDEX 1,5MG", 132, 602, 170, 16),
            new("1CP/J SOIR", 168, 671, 90, 15),
            new("QSP 3 mois", 630, 551, 90, 16),
            new("QSP 1 mois", 631, 601, 90, 16)
        };

        Assert.Equal(["EXFORGE 5MG/80MG QSP 3 mois", "FLUDEX 1,5MG QSP 1 mois", "1CP/J SOIR"], RangeesOcr.Rangees(lues));
    }

    [Fact]
    public void Seconde_lecture_complete_et_prolonge_sans_remplacer_un_nom()
    {
        var premiere = new List<LigneOcr>
        {
            new("EXFORGE 5MG", 170, 552, 180, 16), new("ICP", 160, 937, 30, 15), new("SOIR", 230, 620, 40, 15),
            new("CRESTOR 20", 170, 660, 120, 16)
        };
        var seconde = new List<LigneOcr>
        {
            new("tv 1 ORGE 5MG MG", 168, 553, 200, 16),   // nom mal relu, même plus long : la première lecture est gardée
            new("1CP 2*/J", 160, 600, 70, 15),            // absente de la première : ajoutée
            new("ICP 3'/J", 158, 937, 70, 15),            // prolonge « ICP » : la remplace
            new("ICP]) SOIR", 160, 620, 110, 15),         // prolonge « SOIR » : la remplace
            new("CRESTOR", 170, 660, 80, 16)              // plus courte : ignorée
        };

        Assert.Equal(["EXFORGE 5MG", "1CP 2*/J", "ICP]) SOIR", "CRESTOR 20", "ICP 3'/J"],
            RangeesOcr.Rangees(RangeesOcr.Completer(premiere, seconde)));
    }
}

public class RangeesOcrPencheesTests
{
    /// <summary>Seconde revue du 2026-12-16 : photo penchée, lignes inclinées aux boîtes hautes, rangées voisines jamais fusionnées.</summary>
    [Fact]
    public void Lignes_inclinees_restent_sur_leur_rangee()
    {
        var lues = new List<LigneOcr>
        {
            new("DOLIPRANE 1000MG 1CP 3*/J", 100, 500, 500, 90),   // boîte haute : ligne inclinée
            new("AUGMENTIN 1G 1 sachet 2*/J", 100, 540, 500, 90),   // 40 px plus bas : fusionnée avant
            new("QSP 7 jours", 700, 537, 120, 16),
            new("Nom : TESTNOM", 100, 300, 150, 16),
            new("Ville le 14/12/2026", 600, 302, 200, 16),
            new("ORDONNANCE", 300, 400, 120, 16)
        };

        var rangees = RangeesOcr.Rangees(lues);

        Assert.Contains(rangees, r => r.StartsWith("DOLIPRANE", StringComparison.Ordinal) && !r.Contains("AUGMENTIN", StringComparison.Ordinal));
        Assert.Contains(rangees, r => r.StartsWith("AUGMENTIN", StringComparison.Ordinal));
        Assert.Contains("DOLIPRANE 1000MG 1CP 3*/J QSP 7 jours", rangees);
    }
}
