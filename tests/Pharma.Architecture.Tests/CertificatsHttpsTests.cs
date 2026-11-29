using System.Net;
using System.Net.Security;
using System.Net.Sockets;
using System.Security.Authentication;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text.RegularExpressions;

namespace Pharma.Architecture.Tests;

/// <summary>
/// Une seule autorité de certification par pharmacie (principal, 2e serveur, PC de secours) : contenu de la commande « certificat_https »
/// (src/Pharma.Outils/CertificatHttps.cs, FabriqueCertificats.cs, Plateforme.cs) et du script livré scripts/certificat_https.ps1 (aide et paramètres),
/// et essai réel de la chaîne de certificats, en mémoire (aucun magasin Windows touché).
/// </summary>
public class CertificatsHttpsTests
{
    // Fins de ligne ramenées à LF : un clone avec core.autocrlf=true reçoit les fichiers en CRLF
    private static string Script() => File.ReadAllText(Path.Combine(RacineDepot(), "scripts", "certificat_https.ps1")).Replace("\r\n", "\n");
    private static string Commande() => Sans(File.ReadAllText(Path.Combine(RacineDepot(), "src", "Pharma.Outils", "CertificatHttps.cs")));
    private static string Plateforme() => Sans(File.ReadAllText(Path.Combine(RacineDepot(), "src", "Pharma.Outils", "Plateforme.cs")));
    private static string Fabrique() => Sans(File.ReadAllText(Path.Combine(RacineDepot(), "src", "Pharma.Outils", "FabriqueCertificats.cs")));

    /// <summary>Texte C# sans les lignes de commentaire (« // » et « /// ») et en LF.</summary>
    private static string Sans(string source) => string.Join('\n', source.Replace("\r\n", "\n").Split('\n').Where(l => !l.TrimStart().StartsWith("//", StringComparison.Ordinal)));

    private static string RacineDepot()
    {
        var dossier = new DirectoryInfo(AppContext.BaseDirectory);
        while (dossier is not null && !File.Exists(Path.Combine(dossier.FullName, "PharmaOfficine.slnx")))
            dossier = dossier.Parent;
        return dossier?.FullName ?? throw new DirectoryNotFoundException("Racine du dépôt introuvable.");
    }

    private static string BlocParam(string script)
    {
        var debut = script.IndexOf("\nparam(", StringComparison.Ordinal);
        var fin = script.IndexOf("\n)\n", debut, StringComparison.Ordinal);
        Assert.True(debut > 0 && fin > debut, "Bloc param introuvable");
        return script[debut..fin];
    }

    private static string Methode(string code, string signature, string suivante)
    {
        var debut = code.IndexOf(signature, StringComparison.Ordinal);
        Assert.True(debut >= 0, signature);
        return code[debut..code.IndexOf(suivante, debut, StringComparison.Ordinal)];
    }

    // ----- Contenu du script livré (aide et paramètres) et de la commande « certificat_https » de l'outil -----

    [Fact]
    public void Quatre_modes_exclusifs_par_jeux_de_parametres()
    {
        var script = Script();
        Assert.Contains("DefaultParameterSetName = \"Principal\"", script);
        var param = BlocParam(script);
        foreach (var jeu in new[] { "Principal", "AutrePc", "Importer", "Restaurer" })
            Assert.Contains($"ParameterSetName = \"{jeu}\"", param);
        // Un interrupteur obligatoire par mode non principal : les modes ne se combinent pas
        Assert.Matches(@"Mandatory, ParameterSetName = ""AutrePc""\)\] \[switch\] \$CertificatPourAutrePc", param);
        Assert.Matches(@"Mandatory, ParameterSetName = ""Importer""\)\] \[switch\] \$Importer", param);
        Assert.Matches(@"Mandatory, ParameterSetName = ""Restaurer""\)\] \[switch\] \$RestaurerAutorite", param);
        // Le certificat de l'autre PC n'écrit ni configuration ni pare-feu : ces paramètres ne lui appartiennent pas
        Assert.DoesNotMatch(@"ParameterSetName = ""AutrePc""\)\][^\[]*\[switch\] \$PareFeu", param);
        // La commande choisit le mode par ces interrupteurs, et le mode principal est le défaut
        var commande = Commande();
        Assert.Contains("if (_a.Drapeau(\"RestaurerAutorite\")) return Task.FromResult(Restaurer());", commande);
        Assert.Contains("if (_a.Drapeau(\"CertificatPourAutrePc\")) return Task.FromResult(AutrePc());", commande);
        Assert.Contains("if (_a.Drapeau(\"Importer\")) return Task.FromResult(Importer());", commande);
        Assert.Contains("return Task.FromResult(Principal());", commande);
    }

    [Fact]
    public void Aucune_phrase_de_passe_en_parametre_ni_en_clair()
    {
        var script = Script();
        var param = BlocParam(script);
        Assert.DoesNotMatch(@"(?i)\$\w*(phrase|passe|password|motdepasse|secret)\w*\s*[=,\r\n]", param.Replace("FichierSauvegardeAutorite", ""));
        var commande = Commande();
        Assert.DoesNotMatch("(?i)\"[A-Za-z]*(phrase|passe|password|motdepasse|secret)[A-Za-z]*\"", Regex.Match(commande, @"Parametres =\s*\[[^\]]*\]").Value.Replace("FichierSauvegardeAutorite", ""));
        Assert.DoesNotContain("-AsPlainText", script);
        Assert.DoesNotContain("ConvertTo-SecureString", script);
        // Toute saisie de phrase se fait à l'écran, masquée (jamais d'argument, jamais de lecture visible)
        Assert.Contains("DemanderSecret(", commande);
        Assert.DoesNotContain("DemanderTexte(", commande);
        // Jamais écrite dans un journal ni affichée
        Assert.DoesNotMatch(@"(?i)(Ligne|EcrireLigne|EcrireErreur|Avertissement|Journal|WriteAllText|WriteAllLines|AppendAll\w*)\([^\n]*(\{(phrase|p1|p2|phraseInterne)\}|[,(]\s*(phrase|p1|p2|phraseInterne)\s*[,)])", commande);
    }

    [Fact]
    public void Aucun_export_de_pfx_sans_phrase_de_passe_et_cles_non_exportables_dans_le_magasin()
    {
        var tout = Commande() + Plateforme() + Fabrique();
        // Les exports PFX passent toujours la phrase (surcharge à deux arguments)
        Assert.DoesNotMatch(@"Export\(X509ContentType\.Pfx\)", tout);
        Assert.Matches(@"Export\(X509ContentType\.Pfx, \w+\)", tout);
        // Import dans le magasin : jamais le drapeau Exportable
        Assert.DoesNotMatch(@"X509KeyStorageFlags\.Exportable", tout);
        Assert.Contains("PersistKeySet", Plateforme());
        Assert.Contains("MachineKeySet", Plateforme());
    }

    [Fact]
    public void Configuration_http_localhost_et_https_reseau_dans_tous_les_modes_qui_l_ecrivent()
    {
        var commande = Commande();
        Assert.Contains("Url = $\"http://localhost:{_portHttp}\"", commande);
        Assert.Contains("Url = $\"https://0.0.0.0:{_portHttps}\"", commande);
        Assert.DoesNotContain("http://0.0.0.0", commande);
        Assert.DoesNotContain("AutoriserHttpReseau", commande);
        // Mode importer : même écriture et même règle de pare-feu que le principal (une seule fonction)
        Assert.Single(Regex.Matches(commande, @"Url = \$""https://0\.0\.0\.0"));
        var importer = Methode(commande, "private int Importer()", "private int Principal()");
        Assert.Contains("EcrireConfigurationApi();", importer);
        Assert.Contains("RegleDuPareFeu();", importer);
        // Le 2e serveur et le PC de secours ne créent jamais d'autorité
        Assert.DoesNotContain("NouvelleAutorite", importer);
        // Pare-feu : réseau privé seulement, port https seul
        Assert.Contains("regle.Profiles = ProfilPrive;", Plateforme());
        Assert.DoesNotMatch(@"AjouterEntrante\([^\n]*_portHttp\b", commande);
        Assert.Contains("_c.PareFeu.AjouterEntrante(nom, _portHttps, null,", commande);
    }

    [Fact]
    public void Ancienne_autorite_par_pc_detectee_signalee_jamais_supprimee_automatiquement()
    {
        var commande = Commande();
        Assert.Contains("CN=PharmaOfficine Autorite locale", Fabrique());
        Assert.Contains("SignalerAncienneAutorite", commande);
        Assert.Contains("n'est PAS supprimée", commande);
        // Aucune suppression de certificat n'est faite sur le sujet de l'ancienne autorité : la seule suppression vise les certificats de SERVEUR
        var signalement = Methode(commande, "private void SignalerAncienneAutorite()", "private void EcrireConfigurationApi()");
        Assert.DoesNotContain("Retirer(", signalement);
        Assert.Single(Regex.Matches(commande, @"Certificats\.Retirer\("));
        var retrait = Methode(commande, "private void RetirerAnciensCertificatsServeur", "private int Restaurer()");
        Assert.Contains("x.Subject == FabriqueCertificats.SujetServeur", retrait);
        Assert.DoesNotContain("SujetAutoriteAncienne", retrait);
        Assert.Contains("\"WhatIf\"", commande);
        Assert.Contains("SupportsShouldProcess", Script());
        // Les sujets déjà posés sur les postes ne changent pas (décision du 2026-11-29)
        Assert.Contains("CN=PharmaOfficine Autorite pharmacie", Fabrique());
        Assert.Contains("CN=PharmaOfficine Mobile", Fabrique());
    }

    // ----- Essai réel de la chaîne : les certificats sont fabriqués par le code de l'outil (FabriqueCertificats), en mémoire -----

    private static X509Certificate2 CreerAutorite() => Pharma.Outils.FabriqueCertificats.NouvelleAutorite(Pharma.Outils.FabriqueCertificats.SujetAutorite);

    private static X509Certificate2 CreerServeur(X509Certificate2 autorite, params string[] noms) =>
        Pharma.Outils.FabriqueCertificats.NouveauServeur(autorite, noms, Pharma.Outils.FabriqueCertificats.SujetServeur, Pharma.Outils.FabriqueCertificats.JoursServeur);

    private static bool ChaineValide(X509Certificate2 certificat, X509Certificate2 racine, out X509ChainStatusFlags statut, out int elements)
    {
        using var chaine = new X509Chain();
        chaine.ChainPolicy.RevocationMode = X509RevocationMode.NoCheck;
        chaine.ChainPolicy.TrustMode = X509ChainTrustMode.CustomRootTrust;
        chaine.ChainPolicy.CustomTrustStore.Add(racine);
        var ok = chaine.Build(certificat);
        statut = chaine.ChainStatus.Aggregate(X509ChainStatusFlags.NoError, (a, s) => a | s.Status);
        elements = chaine.ChainElements.Count;
        return ok;
    }

    [Fact]
    public void Certificat_signe_par_l_autorite_exportee_puis_reimportee_est_accepte_avec_les_bons_noms()
    {
        const string phrase = "phrase-d-essai-uniquement-en-memoire";
        using var autorite = CreerAutorite();

        // Sauvegarde du coffre : PFX protégé par phrase de passe, puis restauration sur un autre PC
        var pfx = autorite.Export(X509ContentType.Pfx, phrase);
        using var restauree = X509CertificateLoader.LoadPkcs12(pfx, phrase, X509KeyStorageFlags.EphemeralKeySet);
        Assert.True(restauree.HasPrivateKey);
        Assert.Equal(autorite.Thumbprint, restauree.Thumbprint);
        Assert.Throws<CryptographicException>(() => X509CertificateLoader.LoadPkcs12(pfx, "mauvaise-phrase", X509KeyStorageFlags.EphemeralKeySet));

        // L'autorité restaurée signe le certificat du PC de secours (noms et adresses donnés, rien de deviné)
        using var secours = CreerServeur(restauree, "localhost", "127.0.0.1", "SECOURS", "192.168.1.30");
        Assert.True(ChaineValide(secours, autorite, out var statut, out var elements), $"Chaîne refusée : {statut}");
        Assert.Equal(2, elements);

        var sanExt = secours.Extensions.OfType<X509SubjectAlternativeNameExtension>().Single();
        Assert.Contains("SECOURS", sanExt.EnumerateDnsNames());
        Assert.Contains("localhost", sanExt.EnumerateDnsNames());
        Assert.Contains(IPAddress.Parse("192.168.1.30"), sanExt.EnumerateIPAddresses());
        Assert.DoesNotContain("AUTRE-PC", sanExt.EnumerateDnsNames());
        Assert.Equal(autorite.Subject, secours.Issuer);
        Assert.InRange((secours.NotAfter - DateTime.Now).TotalDays, 824, 826);

        // Le certificat exporté en PFX pour la clé USB se réimporte avec sa clé et reste valide pour les postes
        var pfxSecours = secours.Export(X509ContentType.Pfx, phrase);
        using var importe = X509CertificateLoader.LoadPkcs12(pfxSecours, phrase, X509KeyStorageFlags.EphemeralKeySet);
        Assert.True(importe.HasPrivateKey);
        Assert.True(ChaineValide(importe, autorite, out _, out _));

        // Un poste qui ne connaît que l'ANCIENNE autorité « par PC » refuse le certificat : c'est ce que la conception évite
        using var autreAutorite = CreerAutorite();
        Assert.False(ChaineValide(importe, autreAutorite, out var refus, out _));
        Assert.NotEqual(X509ChainStatusFlags.NoError, refus);
    }

    [Fact]
    public async Task Connexion_tls_reelle_acceptee_pour_le_nom_du_pc_de_secours_et_refusee_pour_un_nom_absent()
    {
        const string phrase = "phrase-d-essai-uniquement-en-memoire";
        using var autorite = CreerAutorite();
        using var serveur = CreerServeur(autorite, "localhost", "127.0.0.1", "SECOURS", "192.168.1.30");
        // Rechargé avec sa clé (comme Kestrel depuis le magasin) ; SChannel exige une clé non éphémère
        using var certificatServeur = X509CertificateLoader.LoadPkcs12(serveur.Export(X509ContentType.Pfx, phrase), phrase, X509KeyStorageFlags.Exportable);

        async Task<SslPolicyErrors> Essayer(string nomAttendu)
        {
            var ecouteur = new TcpListener(IPAddress.Loopback, 0);
            ecouteur.Start();
            try
            {
                var port = ((IPEndPoint)ecouteur.LocalEndpoint).Port;
                var cote = Task.Run(async () =>
                {
                    using var tcp = await ecouteur.AcceptTcpClientAsync();
                    using var tls = new SslStream(tcp.GetStream());
                    try
                    {
                        await tls.AuthenticateAsServerAsync(new SslServerAuthenticationOptions { ServerCertificate = certificatServeur, EnabledSslProtocols = SslProtocols.Tls12 | SslProtocols.Tls13 });
                    }
                    catch (Exception ex) when (ex is AuthenticationException or IOException) { /* le client a refusé */ }
                });
                SslPolicyErrors erreurs = SslPolicyErrors.None;
                using var client = new TcpClient();
                await client.ConnectAsync(IPAddress.Loopback, port);
                using var flux = new SslStream(client.GetStream(), false, (_, cert, chaine, errs) =>
                {
                    // Même décision qu'un poste qui fait confiance à l'autorité de la pharmacie : racine personnalisée, nom contrôlé
                    using var c = new X509Chain();
                    c.ChainPolicy.RevocationMode = X509RevocationMode.NoCheck;
                    c.ChainPolicy.TrustMode = X509ChainTrustMode.CustomRootTrust;
                    c.ChainPolicy.CustomTrustStore.Add(autorite);
                    var ok = c.Build(new X509Certificate2(cert!));
                    erreurs = (ok ? SslPolicyErrors.None : SslPolicyErrors.RemoteCertificateChainErrors) | (errs & SslPolicyErrors.RemoteCertificateNameMismatch);
                    return erreurs == SslPolicyErrors.None;
                });
                try { await flux.AuthenticateAsClientAsync(nomAttendu); } catch (AuthenticationException) { /* refus attendu pour un nom absent */ }
                await cote;
                return erreurs;
            }
            finally { ecouteur.Stop(); }
        }

        Assert.Equal(SslPolicyErrors.None, await Essayer("SECOURS"));
        Assert.Equal(SslPolicyErrors.None, await Essayer("192.168.1.30"));
        Assert.Equal(SslPolicyErrors.RemoteCertificateNameMismatch, await Essayer("INCONNU"));
    }
}
