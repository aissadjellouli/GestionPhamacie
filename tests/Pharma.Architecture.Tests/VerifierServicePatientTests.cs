using System.Diagnostics;
using System.Net;
using System.Net.Sockets;
using System.Text;

namespace Pharma.Architecture.Tests;

/// <summary>
/// Procédure d'installation (2026-12-13, docs/mise-en-production.md, parcours E étape 12.4 et parcours G) : scripts/mep/verifier_service_patient.ps1
/// contrôle en lecture seule que le service patient Tracodex Qarib répond et reste FERMÉ. Le script est lancé contre un faux service local
/// (port tiré par le système), jamais contre un vrai service.
/// </summary>
public sealed class VerifierServicePatientTests
{
    private static string Script => Path.Combine(BaseJetableM4.RacineDepot(), "scripts", "mep", "verifier_service_patient.ps1");
    private static string Powershell => Path.Combine(Environment.SystemDirectory, "WindowsPowerShell", "v1.0", "powershell.exe");

    /// <summary>Faux service : rend (statut, corps JSON) selon le chemin demandé ; une réponse par connexion.</summary>
    private sealed class FauxService : IDisposable
    {
        private readonly TcpListener ecoute = new(IPAddress.Loopback, 0);
        private readonly CancellationTokenSource arret = new();
        public List<string> Requetes { get; } = [];
        public string Adresse { get; }

        public FauxService(Func<string, (int Statut, string Corps)> reponse)
        {
            ecoute.Start();
            Adresse = $"http://127.0.0.1:{((IPEndPoint)ecoute.LocalEndpoint).Port}";
            _ = Task.Run(async () =>
            {
                while (!arret.IsCancellationRequested)
                {
                    TcpClient client;
                    try { client = await ecoute.AcceptTcpClientAsync(arret.Token); }
                    catch (Exception e) when (e is OperationCanceledException or ObjectDisposedException or SocketException) { return; }
                    using (client)
                    {
                        var flux = client.GetStream();
                        var lecteur = new StreamReader(flux, Encoding.ASCII, leaveOpen: true);
                        var ligne = await lecteur.ReadLineAsync() ?? "";
                        while (!string.IsNullOrEmpty(await lecteur.ReadLineAsync())) { }
                        lock (Requetes) Requetes.Add(ligne);
                        var chemin = ligne.Split(' ') is { Length: > 1 } p ? p[1] : "/";
                        var (statut, corps) = reponse(chemin);
                        var octets = Encoding.UTF8.GetBytes(corps);
                        var entete = $"HTTP/1.1 {statut} X\r\nContent-Type: application/json; charset=utf-8\r\nContent-Length: {octets.Length}\r\nConnection: close\r\n\r\n";
                        await flux.WriteAsync(Encoding.ASCII.GetBytes(entete));
                        await flux.WriteAsync(octets);
                    }
                }
            });
        }

        public void Dispose() { arret.Cancel(); ecoute.Stop(); arret.Dispose(); }
    }

    private static (int Code, string Sortie) Lancer(params string[] arguments)
    {
        var info = new ProcessStartInfo(Powershell)
        {
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            CreateNoWindow = true,
            StandardOutputEncoding = Encoding.UTF8,
            StandardErrorEncoding = Encoding.UTF8,
        };
        foreach (var a in new[] { "-NoProfile", "-ExecutionPolicy", "Bypass", "-File", Script }.Concat(arguments)) info.ArgumentList.Add(a);
        using var p = Process.Start(info)!;
        var erreur = p.StandardError.ReadToEndAsync();
        var sortie = p.StandardOutput.ReadToEnd();
        p.WaitForExit();
        return (p.ExitCode, sortie + erreur.GetAwaiter().GetResult());
    }

    private static (int, string) Ferme(string chemin) => chemin == "/sante"
        ? (200, "{\"etat\":\"ok\"}")
        : (503, "{\"status\":503,\"code\":\"service_ferme\"}");

    [Fact]
    public void Service_ferme_et_base_qui_repond_donne_le_code_0_avec_deux_lectures_seulement()
    {
        if (!OperatingSystem.IsWindows() || !File.Exists(Powershell)) return;
        using var faux = new FauxService(Ferme);
        var (code, sortie) = Lancer("-Adresse", faux.Adresse);
        Assert.True(code == 0, sortie);
        Assert.Contains("signaler", sortie);   // « Rien à signaler » ; Windows PowerShell 5.1 écrit les accents dans la page de code de la console
        Assert.All(faux.Requetes, r => Assert.StartsWith("GET ", r));
        Assert.Equal(2, faux.Requetes.Count);
    }

    [Fact]
    public void Verrou_ouvert_alors_que_ferme_est_attendu_donne_le_code_1()
    {
        if (!OperatingSystem.IsWindows() || !File.Exists(Powershell)) return;
        using var faux = new FauxService(c => c == "/sante" ? (200, "{\"etat\":\"ok\"}") : (404, "{\"status\":404,\"code\":\"introuvable\"}"));
        var (code, sortie) = Lancer("-Adresse", faux.Adresse);
        Assert.True(code == 1, sortie);
        Assert.Contains("Patient:Ouvert", sortie);
        // Ouvert attendu : la même réponse est conforme
        Assert.Equal(0, Lancer("-Adresse", faux.Adresse, "-EtatAttendu", "ouvert").Code);
    }

    [Fact]
    public void Base_du_service_injoignable_donne_le_code_1_et_service_absent_le_code_2()
    {
        if (!OperatingSystem.IsWindows() || !File.Exists(Powershell)) return;
        using (var faux = new FauxService(c => c == "/sante" ? (503, "{\"status\":503,\"code\":\"service_ferme\"}") : Ferme(c)))
            Assert.Equal(1, Lancer("-Adresse", faux.Adresse).Code);

        // Port libéré juste avant : rien n'écoute
        var libre = new TcpListener(IPAddress.Loopback, 0);
        libre.Start();
        var port = ((IPEndPoint)libre.LocalEndpoint).Port;
        libre.Stop();
        var (code, sortie) = Lancer("-Adresse", $"http://127.0.0.1:{port}", "-DelaiSecondes", "3");
        Assert.True(code == 2, sortie);
    }

    [Fact]
    public void Le_script_ne_fait_que_lire_et_n_est_pas_livre_en_officine()
    {
        var texte = File.ReadAllText(Script);
        Assert.StartsWith("<#", texte.TrimStart('﻿'));
        Assert.DoesNotMatch(@"(?i)PostAsync|PutAsync|DeleteAsync|SendAsync|-Method\s+(Post|Put|Delete|Patch)", texte);
        Assert.DoesNotMatch(@"(?i)Set-Content|Out-File|Add-Content|Remove-Item|Restart-Service|Stop-Service|Start-Service|Set-ItemProperty|SetEnvironmentVariable", texte);
        var livraison = File.ReadAllText(Path.Combine(BaseJetableM4.RacineDepot(), "scripts", "mep", "creer_livraison.ps1"));
        Assert.DoesNotContain("verifier_service_patient.ps1", livraison);
    }
}
