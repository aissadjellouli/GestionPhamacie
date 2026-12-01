using Pharma.Application.Chifa;
using Pharma.Application.Commun;
using Pharma.Domain.Commun;

namespace Pharma.Application.Tests;

/// <summary>Nomenclature CNAS en mémoire : filtre d'état seulement, liens incertains jamais dans un lot.</summary>
internal sealed class NomenclatureCnasEnMemoire : INomenclatureCnas
{
    public List<CodeCnas> Codes { get; } =
    [
        new("00001", "PRODUIT A", null, null, null, "DCI A", "1/01", "dci_marque_dosage", "ALGERIE", null, null, null, false, false, true, null, null),
        new("00002", "PRODUIT B", null, null, null, "DCI B", "2/01", "dci_marque_dosage", "ALGERIE", null, null, null, false, false, true, null, null),
        new("00003", "PRODUIT C", null, null, null, "DCI C", "3/01", "dci_marque", "ALGERIE", null, null, null, false, false, false, null, null, LienIncertain: true)
    ];
    public FiltreNomenclatureCnas? DernierFiltre { get; private set; }

    private IEnumerable<CodeCnas> Filtrer(FiltreNomenclatureCnas f) => Codes.Where(c => f.Etat switch
    {
        FiltreNomenclatureCnas.AValider => c.AValider,
        FiltreNomenclatureCnas.LienIncertain => c.LienIncertain,
        _ => true
    });

    public Task<Page<CodeCnas>> ListerAsync(FiltreNomenclatureCnas filtre, DemandePage page, CancellationToken ct = default)
    {
        DernierFiltre = filtre;
        var l = Filtrer(filtre).ToList();
        return Task.FromResult(new Page<CodeCnas>(l, l.Count, page.Page, page.Taille));
    }
    public Task<CodeCnas?> LireAsync(string code, CancellationToken ct = default) => Task.FromResult(Codes.FirstOrDefault(c => c.Code == code));
    public Task<SyntheseNomenclatureCnas> SyntheseAsync(CancellationToken ct = default) => Task.FromResult(new SyntheseNomenclatureCnas(3, 2, 0, 0, 1));
    public Task<bool> ModifierAsync(string code, bool majorable20, bool exclu10, long utilisateurId, CancellationToken ct = default) => Task.FromResult(true);

    public Task<LotCodesCnas> LotAsync(FiltreNomenclatureCnas filtre, IReadOnlyCollection<string>? codes, bool majorable20, bool appliquer, long utilisateurId,
        CancellationToken ct = default)
    {
        var choisis = Filtrer(filtre).Where(c => !c.LienIncertain && (codes is null || codes.Contains(c.Code))).ToList();
        if (appliquer)
            foreach (var c in choisis)
                Codes[Codes.IndexOf(c)] = c with { Majorable20 = majorable20, AValider = false, ValideLe = DateTime.UtcNow };
        return Task.FromResult(new LotCodesCnas(choisis.Count, choisis.Select(c => c.Code).ToList()));
    }
}

/// <summary>Écran Nomenclature CNAS et majoration (décisions du titulaire du 2026-12-01) : lien incertain, validation groupée.</summary>
public class NomenclatureCnasTests
{
    private static (NomenclatureCnasService Service, NomenclatureCnasEnMemoire Codes, JournalEspion Journal) Cas(bool titulaire = true)
    {
        var codes = new NomenclatureCnasEnMemoire();
        var journal = new JournalEspion();
        return (new NomenclatureCnasService(codes, new DroitsFactices { Titulaire = titulaire }, journal), codes, journal);
    }

    [Fact]
    public async Task Lien_incertain_aucune_action_de_majoration()
    {
        var (service, _, journal) = Cas();
        var e = await Assert.ThrowsAsync<RegleMetierException>(() => service.ModifierAsync("00003", true, false, 1));
        Assert.Contains("lien incertain", e.Message);
        await Assert.ThrowsAsync<RegleMetierException>(() =>
            service.ValiderLotAsync(new FiltreNomenclatureCnas(null, FiltreNomenclatureCnas.LienIncertain), null, true, true, 1));
        Assert.Empty(journal.Actions);
    }

    [Fact]
    public async Task Validation_groupee_compte_puis_applique_et_journalise_une_ligne()
    {
        var (service, codes, journal) = Cas();
        var filtre = new FiltreNomenclatureCnas("  dci ", "tous", " Labo X ");
        var simule = await service.ValiderLotAsync(filtre, null, true, confirmer: false, 1);
        Assert.Equal(2, simule.Nombre);   // le lien incertain n'est jamais compté
        Assert.Empty(journal.Actions);
        var fait = await service.ValiderLotAsync(filtre, null, true, confirmer: true, 1);
        Assert.Equal(2, fait.Nombre);
        Assert.All(codes.Codes.Where(c => !c.LienIncertain), c => Assert.True(c.Majorable20 && !c.AValider));
        Assert.Equal([NomenclatureCnasService.ActionLot], journal.Actions);
        Assert.Equal(2, journal.Details[0]["nombre"]);
        Assert.Equal("filtre", journal.Details[0]["portee"]);
        Assert.Equal("état tous, recherche « dci », laboratoire « Labo X »", journal.Details[0]["filtre"]);
    }

    [Fact]
    public async Task Validation_de_la_page_seulement_ses_codes()
    {
        var (service, codes, journal) = Cas();
        var fait = await service.ValiderLotAsync(new FiltreNomenclatureCnas(null), ["00001"], false, confirmer: true, 1);
        Assert.Equal(["00001"], fait.Codes);
        Assert.True(codes.Codes.Single(c => c.Code == "00002").AValider);
        Assert.Equal("page", journal.Details[0]["portee"]);
        await Assert.ThrowsAsync<RegleMetierException>(() => service.ValiderLotAsync(new FiltreNomenclatureCnas(null), [], true, true, 1));
    }

    [Fact]
    public async Task Reserve_au_titulaire()
    {
        var (service, _, _) = Cas(titulaire: false);
        await Assert.ThrowsAnyAsync<Exception>(() => service.ValiderLotAsync(new FiltreNomenclatureCnas(null), null, true, false, 1));
    }
}
