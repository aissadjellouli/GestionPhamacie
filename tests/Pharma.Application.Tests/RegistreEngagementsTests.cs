using Pharma.Editeur;

namespace Pharma.Application.Tests;

/// <summary>Registre des engagements de l'éditeur délivrés (conformité fiscale, F4) : lignes chaînées par empreintes, chaîne vérifiée, jamais complété si rompue.</summary>
public sealed class RegistreEngagementsTests : IDisposable
{
    private readonly string _tmp = Path.Combine(Path.GetTempPath(), "registre_" + Guid.NewGuid().ToString("N"));

    public RegistreEngagementsTests() => Directory.CreateDirectory(_tmp);

    public void Dispose()
    {
        try { Directory.Delete(_tmp, recursive: true); } catch (IOException) { }
    }

    private string Fichier => Path.Combine(_tmp, "editeur", "registre-engagements.jsonl");

    private void Ajouter(string officine, string agrement = "16/0042", string version = "2026.11.0", string signataire = "Responsable Éditeur") =>
        RegistreEngagements.Ajouter(Fichier, officine, agrement, version, new DateOnly(2026, 12, 13), signataire);

    [Fact]
    public void Chaque_ligne_porte_le_sha256_de_la_precedente_et_la_chaine_se_verifie()
    {
        Ajouter("Pharmacie A");
        Ajouter("Pharmacie B", "16/0043");
        Ajouter("Pharmacie C", "31/0007", "2026.12.0");

        var lignes = RegistreEngagements.Lire(Fichier);
        Assert.Equal([1, 2, 3], lignes.Select(l => l.Rang));
        Assert.Equal(RegistreEngagements.Origine, lignes[0].Precedente);
        Assert.Equal(lignes[0].Empreinte, lignes[1].Precedente);
        Assert.Equal(lignes[1].Empreinte, lignes[2].Precedente);
        Assert.Equal("16/0043", lignes[1].Agrement);
        Assert.Equal(64, lignes[2].Empreinte.Length);
        Assert.Equal(RegistreEngagements.Empreinte(2, "Pharmacie B", "16/0043", "2026.11.0", new DateOnly(2026, 12, 13), "Responsable Éditeur", lignes[0].Empreinte), lignes[1].Empreinte);

        var controle = RegistreEngagements.Verifier(lignes);
        Assert.True(controle.Intacte);
        Assert.Equal(lignes[2].Empreinte, controle.EmpreinteDeTete);
        Assert.True(RegistreEngagements.Verifier([]).Intacte);
    }

    [Fact]
    public void Modifier_retirer_ou_intercaler_une_ligne_rompt_la_chaine_et_le_registre_n_est_plus_complete()
    {
        Ajouter("Pharmacie A");
        Ajouter("Pharmacie B");
        Ajouter("Pharmacie C");
        var texte = File.ReadAllText(Fichier);

        // Contenu modifié (officine changée, empreinte gardée)
        File.WriteAllText(Fichier, texte.Replace("Pharmacie B", "Pharmacie Z"));
        var modifie = RegistreEngagements.Verifier(RegistreEngagements.Lire(Fichier));
        Assert.False(modifie.Intacte);
        Assert.Equal(2, modifie.RangEnDefaut);
        Assert.Contains("modifiée", modifie.Motif);

        // Ligne retirée au milieu
        var lignes = texte.Split('\n', StringSplitOptions.RemoveEmptyEntries);
        File.WriteAllText(Fichier, string.Join('\n', lignes[0], lignes[2]) + "\n");
        var retiree = RegistreEngagements.Verifier(RegistreEngagements.Lire(Fichier));
        Assert.False(retiree.Intacte);
        Assert.Equal(2, retiree.RangEnDefaut);

        // Lignes échangées
        File.WriteAllText(Fichier, string.Join('\n', lignes[1], lignes[0], lignes[2]) + "\n");
        Assert.False(RegistreEngagements.Verifier(RegistreEngagements.Lire(Fichier)).Intacte);

        // Registre rompu : jamais complété, fichier intact
        var avant = File.ReadAllText(Fichier);
        var e = Assert.Throws<ArgumentException>(() => Ajouter("Pharmacie D"));
        Assert.Contains("rompue", e.Message);
        Assert.Equal(avant, File.ReadAllText(Fichier));

        // Ligne illisible
        File.WriteAllText(Fichier, "pas du json\n");
        Assert.Throws<ArgumentException>(() => RegistreEngagements.Lire(Fichier));
        Assert.Throws<ArgumentException>(() => Ajouter("Pharmacie E"));
    }

    [Fact]
    public void Les_champs_sont_obligatoires_sur_une_ligne_et_rien_n_est_ecrit_en_cas_de_refus()
    {
        Assert.Throws<ArgumentException>(() => Ajouter(""));
        Assert.Throws<ArgumentException>(() => Ajouter("Pharmacie", agrement: " "));
        Assert.Throws<ArgumentException>(() => Ajouter("Pharmacie", version: ""));
        Assert.Throws<ArgumentException>(() => Ajouter("Pharmacie", signataire: ""));
        Assert.Throws<ArgumentException>(() => Ajouter("Pharmacie\nB"));
        Assert.Throws<ArgumentException>(() => Ajouter(new string('x', 201)));
        Assert.False(File.Exists(Fichier) && new FileInfo(Fichier).Length > 0);
    }

    [Fact]
    public async Task Les_commandes_ajoutent_puis_listent_et_signalent_une_chaine_rompue_par_le_code_de_retour()
    {
        Assert.Equal(0, await Program.Main(["engagement-ajouter", "--registre", Fichier, "--officine", "Pharmacie A", "--agrement", "16/0042", "--version", "2026.11.0",
            "--signataire", "Responsable", "--date", "2026-12-13"]));
        Assert.Equal(0, await Program.Main(["engagement-lister", "--registre", Fichier]));
        Assert.Equal(1, await Program.Main(["engagement-ajouter", "--registre", Fichier, "--officine", "B", "--agrement", "1", "--version", "v", "--signataire", "S", "--date", "13/12/2026"]));
        Assert.Equal(1, await Program.Main(["engagement-ajouter", "--registre", Fichier, "--officine", "B", "--agrement", "1", "--version", "v"]));   // signataire manquant

        File.WriteAllText(Fichier, File.ReadAllText(Fichier).Replace("Pharmacie A", "Pharmacie X"));
        Assert.Equal(1, await Program.Main(["engagement-lister", "--registre", Fichier]));
        Assert.Single(RegistreEngagements.Lire(Fichier));
    }
}
