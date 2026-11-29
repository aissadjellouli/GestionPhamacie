namespace Pharma.Architecture.Tests;

/// <summary>
/// Règle de pare-feu du port PostgreSQL pour le 2e serveur : la logique est dans la commande « ouvrir-port-base » de l'outil
/// (src/Pharma.Outils/OuvrirPortBase.cs, PareFeuCommun.cs), le script livré scripts/second-serveur/ouvrir-port-base.ps1 n'en garde que l'aide et
/// les paramètres (le port 5432 n'est jamais ouvert au reste du réseau). Aucune règle de pare-feu n'est lue ni écrite ; le comportement est
/// essayé avec un pare-feu simulé dans Pharma.Application.Tests (OutilsSecondServeurTests).
/// </summary>
public class PareFeuBaseSecondServeurTests
{
    private static string Script() => File.ReadAllText(Path.Combine(RacineDepot(), "scripts", "second-serveur", "ouvrir-port-base.ps1"));
    private static string Commande() => File.ReadAllText(Path.Combine(RacineDepot(), "src", "Pharma.Outils", "OuvrirPortBase.cs"));
    private static string Commun() => File.ReadAllText(Path.Combine(RacineDepot(), "src", "Pharma.Outils", "PareFeuCommun.cs"));

    private static string RacineDepot()
    {
        var dossier = new DirectoryInfo(AppContext.BaseDirectory);
        while (dossier is not null && !File.Exists(Path.Combine(dossier.FullName, "PharmaOfficine.slnx")))
            dossier = dossier.Parent;
        return dossier?.FullName ?? throw new DirectoryNotFoundException("Racine du dépôt introuvable.");
    }

    [Fact]
    public void Adresse_du_second_serveur_obligatoire_et_sans_valeur_par_defaut()
    {
        var script = Script();
        Assert.Matches(@"\[Parameter\(Mandatory\)\]\s*\[string\]\$AdresseSecond\s*,", script);
        Assert.DoesNotMatch(@"\$AdresseSecond\s*=", script.Split("param(")[1].Split("\n)")[0]);
        // La commande exige le paramètre et ne lui donne aucune valeur par défaut
        var commande = Commande();
        Assert.Contains("a.Obligatoire(\"AdresseSecond\")", commande);
        // Une seule IPv4 unicast : ni plage, ni Any
        Assert.Contains("OutilsPareFeu.ControlerAdresseUnique(adresse", commande);
        Assert.Contains("ni plage, ni masque, ni « Any »", commande);
        var commun = Commun();
        Assert.Contains(@"^\d{1,3}(\.\d{1,3}){3}$", commun);
        Assert.Contains("IPAddress.TryParse(adresse", commun);
        Assert.Contains("octets[0] == 0 || octets[0] == 127 || octets[0] >= 224", commun);
    }

    [Fact]
    public void Regle_entrante_tcp_profil_prive_limitee_a_l_adresse_distante()
    {
        var commande = Commande();
        Assert.Contains("c.PareFeu.AjouterEntrante(NomRegle, port, adresse,", commande);
        Assert.Contains("a.Entier(\"Port\", 5432)", commande);
        // La règle créée par le pare-feu Windows : entrante, TCP, autorisée, profil Privé (jamais Public ni tous les profils)
        var plateforme = File.ReadAllText(Path.Combine(RacineDepot(), "src", "Pharma.Outils", "Plateforme.cs"));
        var ajout = plateforme[plateforme.IndexOf("public void AjouterEntrante", StringComparison.Ordinal)..];
        ajout = ajout[..ajout.IndexOf("Rules.Add", StringComparison.Ordinal)];
        Assert.Contains("regle.Direction = Entree;", ajout);
        Assert.Contains("regle.Protocol = 6;", ajout);
        Assert.Contains("regle.Action = Autoriser;", ajout);
        Assert.Contains("regle.Profiles = ProfilPrive;", ajout);
        Assert.Contains("if (adresseDistante is not null) regle.RemoteAddresses = adresseDistante;", ajout);
        Assert.Contains("ProfilPrive = 2", plateforme);
        Assert.DoesNotContain("RemoteAddresses = \"*\"", plateforme);
        Assert.DoesNotContain("LocalSubnet", commande + plateforme);
    }

    [Fact]
    public void Nom_de_regle_fixe_et_remplacement_sans_doublon()
    {
        var commande = Commande();
        Assert.Contains("public const string NomRegle = \"Tracodex PostgreSQL 5432 (2e serveur)\"", commande);
        Assert.Contains("OutilsPareFeu.AvecNom(c, NomRegle)", commande);
        Assert.True(commande.IndexOf("if (anciennes.Count > 0) c.PareFeu.Supprimer(NomRegle);", StringComparison.Ordinal)
                    < commande.IndexOf("c.PareFeu.AjouterEntrante", StringComparison.Ordinal),
            "L'ancienne règle doit être retirée avant la création de la nouvelle.");
    }

    [Fact]
    public void Whatif_supporte_et_aucune_action_hors_autorisation()
    {
        var script = Script();
        Assert.Contains("[CmdletBinding(SupportsShouldProcess", script);
        var commande = Commande();
        Assert.Contains("\"WhatIf\"", commande);
        Assert.Contains("[SIMULATION]", commande);
        // La création et la suppression de règle sont protégées par l'autorisation (jamais en simulation) : aucune au premier niveau
        foreach (var appel in new[] { "c.PareFeu.Supprimer(NomRegle);", "c.PareFeu.AjouterEntrante(" })
            foreach (var index in Occurrences(commande, appel))
                Assert.Contains("OutilsPareFeu.Autorise(", commande[Math.Max(0, index - 600)..index]);
        var commun = Commun();
        Assert.Contains("if (simulation) return false;", commun);
        Assert.DoesNotContain("-Force", commande);
    }

    [Fact]
    public void Avertit_si_une_autre_regle_ouvre_le_port()
    {
        var commande = Commande();
        var commun = Commun();
        Assert.Contains("OutilsPareFeu.ControlerAutresRegles(c, NomRegle, port)", commande);
        Assert.Contains("c.Avertissement(", commun);
        Assert.Contains("OUVERTE À TOUT LE RÉSEAU", commun);
        Assert.Contains("!r.Nom.Equals(nomRegle", commun);
        // Seules les règles entrantes, actives et qui autorisent comptent
        Assert.Contains("r.Entrante && r.Active && r.Autorise", commun);
    }

    [Fact]
    public void Ne_touche_ni_pg_hba_ni_postgresql_conf_et_renvoie_vers_preparer_principal()
    {
        var commande = Commande();
        Assert.DoesNotContain("File.AppendAllLines", commande);
        Assert.DoesNotContain("File.WriteAllLines", commande);
        Assert.DoesNotContain("ALTER SYSTEM", commande);
        Assert.Contains("preparer-principal.ps1", commande);
        // Cohérence : la commande de préparation limite pg_hba.conf au /32 du 2e serveur et gère listen_addresses
        var preparer = File.ReadAllText(Path.Combine(RacineDepot(), "src", "Pharma.Outils", "PreparerPrincipal.cs"));
        Assert.Contains("{adresseSecond}/32", preparer);
        Assert.Contains("listen_addresses", preparer);
        Assert.DoesNotContain("0.0.0.0/0", preparer);
    }

    private static IEnumerable<int> Occurrences(string texte, string motif)
    {
        for (var i = texte.IndexOf(motif, StringComparison.Ordinal); i >= 0; i = texte.IndexOf(motif, i + 1, StringComparison.Ordinal))
            yield return i;
    }
}
