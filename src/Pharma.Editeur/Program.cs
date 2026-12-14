using System.Globalization;
using System.Security.Cryptography;
using Pharma.Application.Livraison;
using Pharma.Application.Offre;

namespace Pharma.Editeur;

/// <summary>
/// Outil de l'éditeur (docs/offre-et-options.md, script 172) : génère la clé de signature (fichier chiffré par un mot de passe, hors de
/// tout dépôt), signe les codes d'activation d'une pharmacie et relit un code. Le mot de passe est demandé au clavier (sans écho) ou lu
/// dans la variable d'environnement PHARMA_EDITEUR_MDP. Jamais livré aux pharmacies.
/// </summary>
public static class Program
{
    public const string FichierCle = "cle-editeur.pem", FichierPublique = "cle-editeur-publique.txt", VariableMotDePasse = "PHARMA_EDITEUR_MDP";
    public const int MotDePasseMin = 12;

    public static async Task<int> Main(string[] args)
    {
        try
        {
            return (args.FirstOrDefault() ?? "aide") switch
            {
                "generer-cle" => GenererCle(Option(args, "--dossier") ?? throw new ArgumentException("Option --dossier <dossier> obligatoire.")),
                "cle-publique" => ClePublique(Exiger(args, "--cle")),
                "signer" => Signer(args),
                "lire" => Lire(Exiger(args, "--code"), Option(args, "--cle-publique")),
                "signer-livraison" => await SignerLivraisonAsync(args),
                "verifier-livraison" => await VerifierLivraisonAsync(args),
                "engagement-ajouter" => EngagementAjouter(args),
                "engagement-lister" => EngagementLister(Exiger(args, "--registre")),
                _ => Aide()
            };
        }
        catch (Exception e) when (e is ArgumentException or ActivationInvalideException or LivraisonInvalideException or CryptographicException or IOException)
        {
            Console.Error.WriteLine($"Refusé : {e.Message}");
            return 1;
        }
    }

    private static int Aide()
    {
        Console.WriteLine("""
            Tracodex.Editeur : activations de l'offre (signées par l'éditeur)

              generer-cle  --dossier <dossier>
                  Crée la clé de signature : cle-editeur.pem (chiffrée par le mot de passe, à copier aussi sur une clé USB rangée à part)
                  et cle-editeur-publique.txt (à intégrer au programme : CleEditeur.PrincipaleBase64, ou SecoursBase64 pour la clé de
                  secours, générée dans un autre dossier avec un autre mot de passe). Refuse d'écraser une clé existante.
              cle-publique --cle <cle-editeur.pem>
                  Affiche la clé publique d'une clé existante.
              signer --cle <cle-editeur.pem> --officine <code de l'officine> --nif <NIF> --postes <n>
                     --serveur <empreinte> [--serveur <empreinte> …] [--packs A,B,…|tous] [--scanners <n>] [--fin AAAA-MM-JJ] [--transition]
                  Signe un code d'activation version 2 (--transition : code « tout compris » de la mise en place, --fin obligatoire).
                  --serveur : empreinte de chaque serveur de l'officine (principal, 2e serveur, PC de secours), 1 à 3, obligatoire ;
                  lue dans Administration › Mon offre ou par « Tracodex.Api.exe --empreinte-serveur » sur le serveur.
              lire --code <code> [--cle-publique <base64>]
                  Affiche le contenu d'un code ; avec la clé publique, contrôle aussi sa signature.

              signer-livraison --cle <cle-livraison.pem> --dossier <livraison> [--essai]
                  Écrit manifeste-livraison.json (SHA-256 de chaque fichier) et manifeste-livraison.sig à la racine de la livraison, signés par la
                  clé de LIVRAISON (paire dédiée, distincte de la clé des codes d'offre ; générée par generer-cle dans son propre dossier).
                  Appelé par scripts\mep\creer_livraison.ps1 ; sert aussi de sortie de secours de l'éditeur : nouveau manifeste signé après un
                  correctif qu'il a validé (docs/protection-du-code.md § 10). --essai : manifeste marqué « essai » (clé de test, jamais livrable).
              verifier-livraison --dossier <livraison> [--cle-publique <base64>]
                  Contrôle les fichiers d'une livraison contre son manifeste (sans clé publique : celle du programme, CleLivraison).

              engagement-ajouter --registre <fichier> --officine <nom> --agrement <n°> --version <version> --signataire <nom> [--date AAAA-MM-JJ]
                  Ajoute au registre des engagements de l'éditeur délivrés (conformité fiscale) une ligne : officine, n° d'agrément, version, date
                  (aujourd'hui par défaut), signataire. Chaque ligne porte le SHA-256 de la précédente. Le registre est créé s'il n'existe pas ;
                  un registre dont la chaîne est rompue n'est jamais complété. Fichier de l'éditeur, à sauvegarder hors du PC, jamais livré.
              engagement-lister --registre <fichier>
                  Liste le registre et contrôle la chaîne (code de retour 1 si elle est rompue). Noter l'empreinte de tête affichée ailleurs : la
                  suppression de la dernière ligne ne se voit que par elle.

            Mot de passe : demandé au clavier, ou variable d'environnement PHARMA_EDITEUR_MDP.
            """);
        return 0;
    }

    /// <summary>Crée la paire de clés ECDSA P-256 ; la clé privée est chiffrée (PBKDF2-SHA256, 600 000 itérations, AES-256).</summary>
    public static int GenererCle(string dossier, string? motDePasse = null)
    {
        var fichier = Path.Combine(dossier, FichierCle);
        if (File.Exists(fichier)) throw new ArgumentException($"Une clé existe déjà : {fichier} (jamais écrasée).");
        var mdp = motDePasse ?? MotDePasse("Mot de passe de la clé", confirmer: true);
        if (mdp.Length < MotDePasseMin) throw new ArgumentException($"Mot de passe trop court ({MotDePasseMin} caractères au moins).");
        Directory.CreateDirectory(dossier);
        using var ecdsa = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        var pem = ecdsa.ExportEncryptedPkcs8PrivateKeyPem(mdp, new PbeParameters(PbeEncryptionAlgorithm.Aes256Cbc, HashAlgorithmName.SHA256, 600_000));
        File.WriteAllText(fichier, pem);
        var publique = Convert.ToBase64String(ecdsa.ExportSubjectPublicKeyInfo());
        File.WriteAllText(Path.Combine(dossier, FichierPublique), publique + Environment.NewLine);
        Console.WriteLine($"Clé créée : {fichier}");
        Console.WriteLine("Copiez ce fichier sur une clé USB rangée à part. Sans lui ou sans son mot de passe, plus aucun code ne peut être signé.");
        Console.WriteLine($"Clé publique (à intégrer au programme : CleEditeur.PrincipaleBase64 pour les codes d'offre, ou CleLivraison.PrincipaleBase64 pour les livraisons ; SecoursBase64 pour la clé de secours) :{Environment.NewLine}{publique}");
        return 0;
    }

    private static int ClePublique(string fichier)
    {
        using var ecdsa = Charger(fichier, MotDePasse("Mot de passe de la clé"));
        Console.WriteLine(Convert.ToBase64String(ecdsa.ExportSubjectPublicKeyInfo()));
        return 0;
    }

    private static int Signer(string[] args)
    {
        var activation = Activation(args, DateTime.UtcNow);
        CodeActivation.Controler(activation);
        using var ecdsa = Charger(Exiger(args, "--cle"), MotDePasse("Mot de passe de la clé"));
        var code = Signer(activation, ecdsa);
        Console.WriteLine($"Pharmacie {activation.Officine} · NIF {activation.Nif} · {activation.Postes} poste(s) · packs "
                          + $"{PacksOffre.Afficher(activation.Packs)} · scanners {activation.ScannersMobiles} · "
                          + $"{(activation.Fin is { } f ? $"jusqu'au {f:dd/MM/yyyy}" : "définitive")}{(activation.Transition ? " · transition" : "")}");
        Console.WriteLine($"Serveurs autorisés : {string.Join(", ", activation.Serveurs!.Select(EmpreinteServeur.Afficher))}");
        Console.WriteLine(code);
        return 0;
    }

    /// <summary>Signe et relit aussitôt le code avec la clé publique (un code qui ne se relit pas n'est jamais rendu).</summary>
    public static string Signer(ActivationOffre activation, ECDsa clePrivee)
    {
        var contenu = CodeActivation.Contenu(activation);
        var code = CodeActivation.Composer(contenu, clePrivee.SignData(contenu, HashAlgorithmName.SHA256, DSASignatureFormat.IeeeP1363FixedFieldConcatenation));
        CodeActivation.Lire(code, clePrivee.ExportSubjectPublicKeyInfo());
        return code;
    }

    /// <summary>Activation décrite par les options de la commande « signer » (règles d'arguments pures, testées).</summary>
    public static ActivationOffre Activation(string[] args, DateTime maintenantUtc)
    {
        var officine = Guid.TryParse(Exiger(args, "--officine"), out var g) ? g : throw new ArgumentException("Code de l'officine invalide (attendu : son identifiant, ex. 3f2a…).");
        var nif = CodeActivation.NormaliserNif(Exiger(args, "--nif"));
        var transition = args.Contains("--transition");
        var packsTexte = Option(args, "--packs");
        IReadOnlyList<string> packs = transition || packsTexte is "tous"
            ? PacksOffre.Tous.Select(p => p.Code).ToList()
            : (packsTexte ?? "").Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).Select(p => p.ToUpperInvariant()).ToList();
        var postes = int.TryParse(Exiger(args, "--postes"), out var n) ? n : throw new ArgumentException("Nombre de postes invalide.");
        var scanners = Option(args, "--scanners") is { } s ? int.TryParse(s, out var m) ? m : throw new ArgumentException("Nombre de scanners invalide.") : 0;
        DateOnly? fin = Option(args, "--fin") is { } f
            ? DateOnly.TryParseExact(f, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var d) ? d : throw new ArgumentException("Date de fin invalide (AAAA-MM-JJ).")
            : null;
        return new ActivationOffre(officine, nif, DateTime.SpecifyKind(maintenantUtc, DateTimeKind.Utc), packs, postes, scanners, fin, transition,
            Serveurs(args));
    }

    /// <summary>
    /// Empreintes des serveurs autorisés (option --serveur, répétable, 1 à 3, obligatoire) : l'outil ne signe plus que des codes version 2
    /// (décision du titulaire du 2026-11-27, point 5).
    /// </summary>
    public static IReadOnlyList<string> Serveurs(string[] args)
    {
        var liste = new List<string>();
        for (var i = 0; i < args.Length; i++)
        {
            if (args[i] != "--serveur") continue;
            var valeur = i + 1 < args.Length ? args[i + 1] : null;
            liste.Add(EmpreinteServeur.Normaliser(valeur)
                      ?? throw new ArgumentException($"Empreinte de serveur invalide : « {valeur} » (attendu : {EmpreinteServeur.Caracteres} caractères 0-9 A-F, par groupes de 4)."));
        }
        if (liste.Count == 0)
            throw new ArgumentException("Option --serveur <empreinte> obligatoire (1 à 3 fois) : empreinte lue dans Mon offre ou par « Tracodex.Api.exe --empreinte-serveur ».");
        if (liste.Count > CodeActivation.ServeursMax) throw new ArgumentException($"{CodeActivation.ServeursMax} serveurs au plus (--serveur).");
        if (liste.Distinct().Count() != liste.Count) throw new ArgumentException("Même empreinte de serveur donnée deux fois.");
        return liste;
    }

    private static async Task<int> SignerLivraisonAsync(string[] args)
    {
        var dossier = Path.GetFullPath(Exiger(args, "--dossier"));
        if (!Directory.Exists(dossier)) throw new ArgumentException($"Dossier de livraison introuvable : {dossier}");
        using var ecdsa = Charger(Exiger(args, "--cle"), MotDePasse("Mot de passe de la clé de livraison"));
        await SignerLivraisonAsync(dossier, ecdsa, args.Contains("--essai"), DateTime.UtcNow);
        var m = ManifesteLivraison.Lire(File.ReadAllBytes(Path.Combine(dossier, ManifesteLivraison.NomManifeste)),
            Convert.FromBase64String(File.ReadAllText(Path.Combine(dossier, ManifesteLivraison.NomSignature)).Trim()), [ecdsa.ExportSubjectPublicKeyInfo()]);
        Console.WriteLine($"Manifeste signé : {m.Fichiers.Count} fichier(s){(m.Essai ? " (ESSAI : ne se livre pas)" : "")}.");
        return 0;
    }

    /// <summary>Écrit le manifeste et sa signature à la racine du dossier (la clé privée n'est jamais écrite ni journalisée).</summary>
    public static async Task SignerLivraisonAsync(string dossier, ECDsa clePrivee, bool essai, DateTime maintenantUtc)
    {
        var manifeste = await ControleLivraison.ConstruireAsync(dossier, essai, maintenantUtc);   // revue n° 111 : async de bout en bout
        var contenu = ManifesteLivraison.Serialiser(manifeste);
        await File.WriteAllBytesAsync(Path.Combine(dossier, ManifesteLivraison.NomManifeste), contenu);
        await File.WriteAllTextAsync(Path.Combine(dossier, ManifesteLivraison.NomSignature), Convert.ToBase64String(ManifesteLivraison.Signer(contenu, clePrivee)));
    }

    private static async Task<int> VerifierLivraisonAsync(string[] args)
    {
        var dossier = Path.GetFullPath(Exiger(args, "--dossier"));
        IReadOnlyList<byte[]> cles = Option(args, "--cle-publique") is { } c ? [Convert.FromBase64String(c)] : CleLivraison.Publiques;
        var sousDossiers = Directory.GetDirectories(dossier).Select(Path.GetFileName).OfType<string>().ToList();
        var r = await ControleLivraison.ControlerAsync(dossier, sousDossiers, cles);
        Console.WriteLine(r.Conforme ? $"Conforme : {r.Resume()}" : $"NON CONFORME : {r.Resume(50)}");
        return r.Conforme ? 0 : 1;
    }

    private static int EngagementAjouter(string[] args)
    {
        var date = Option(args, "--date") is { } d
            ? DateOnly.TryParseExact(d, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var v) ? v : throw new ArgumentException("Date invalide (AAAA-MM-JJ).")
            : DateOnly.FromDateTime(DateTime.UtcNow);
        var e = RegistreEngagements.Ajouter(Exiger(args, "--registre"), Exiger(args, "--officine"), Exiger(args, "--agrement"), Exiger(args, "--version"), date, Exiger(args, "--signataire"));
        Console.WriteLine($"Engagement n° {e.Rang} ajouté : {e.Officine} · agrément {e.Agrement} · version {e.Version} · {e.Date:yyyy-MM-dd} · {e.Signataire}");
        Console.WriteLine($"Empreinte de tête : {e.Empreinte}");
        return 0;
    }

    private static int EngagementLister(string registre)
    {
        var lignes = RegistreEngagements.Lire(registre);
        foreach (var e in lignes)
            Console.WriteLine($"{e.Rang,4}  {e.Date:yyyy-MM-dd}  {e.Officine}  agrément {e.Agrement}  version {e.Version}  signataire {e.Signataire}  {e.Empreinte[..12]}…");
        var controle = RegistreEngagements.Verifier(lignes);
        if (controle.Intacte)
        {
            Console.WriteLine(lignes.Count == 0 ? "Registre vide (aucun engagement délivré)." : $"Chaîne intacte : {lignes.Count} engagement(s). Empreinte de tête : {controle.EmpreinteDeTete}");
            return 0;
        }
        Console.Error.WriteLine($"CHAÎNE ROMPUE au rang {controle.RangEnDefaut} : {controle.Motif}. Ne pas compléter ce registre ; le comparer à sa sauvegarde.");
        return 1;
    }

    private static int Lire(string code, string? clePublique)
    {
        var a = clePublique is null ? CodeActivation.LireSansControle(code) : CodeActivation.Lire(code, Convert.FromBase64String(clePublique));
        Console.WriteLine($"Officine : {a.Officine}{Environment.NewLine}NIF : {a.Nif}{Environment.NewLine}Signé le : {a.EmiseLeUtc:yyyy-MM-dd HH:mm} UTC");
        Console.WriteLine($"Postes : {a.Postes}{Environment.NewLine}Scanners mobiles : {a.ScannersMobiles}");
        Console.WriteLine($"Packs : {PacksOffre.Afficher(a.Packs)}");
        Console.WriteLine($"Fin : {(a.Fin is { } f ? f.ToString("yyyy-MM-dd") : "définitive")}{(a.Transition ? " (transition)" : "")}");
        Console.WriteLine(a.Serveurs is { } s
            ? $"Serveurs autorisés (version 2) : {string.Join(", ", s.Select(EmpreinteServeur.Afficher))}"
            : "Serveurs autorisés : aucun (version 1, code non lié au serveur : à remplacer par un code version 2).");
        Console.WriteLine(clePublique is null ? "Signature NON contrôlée (ajoutez --cle-publique)." : "Signature contrôlée : émise par l'éditeur.");
        return 0;
    }

    public static ECDsa Charger(string fichier, string motDePasse)
    {
        if (!File.Exists(fichier)) throw new ArgumentException($"Clé introuvable : {fichier}");
        var ecdsa = ECDsa.Create();
        try { ecdsa.ImportFromEncryptedPem(File.ReadAllText(fichier), motDePasse); }
        catch (CryptographicException) { ecdsa.Dispose(); throw new ArgumentException("Mot de passe faux ou clé illisible."); }
        return ecdsa;
    }

    private static string MotDePasse(string invite, bool confirmer = false)
    {
        if (Environment.GetEnvironmentVariable(VariableMotDePasse) is { Length: > 0 } v) return v;
        var mdp = Saisir($"{invite} : ");
        if (confirmer && Saisir("Confirmez le mot de passe : ") != mdp) throw new ArgumentException("Les deux mots de passe diffèrent.");
        return mdp;
    }

    private static string Saisir(string invite)
    {
        Console.Write(invite);
        if (Console.IsInputRedirected) return Console.ReadLine() ?? "";
        var texte = new System.Text.StringBuilder();
        while (true)
        {
            var k = Console.ReadKey(intercept: true);
            if (k.Key == ConsoleKey.Enter) break;
            if (k.Key == ConsoleKey.Backspace) { if (texte.Length > 0) texte.Length--; continue; }
            if (!char.IsControl(k.KeyChar)) texte.Append(k.KeyChar);
        }
        Console.WriteLine();
        return texte.ToString();
    }

    private static string? Option(string[] args, string nom)
    {
        var i = Array.IndexOf(args, nom);
        return i >= 0 && i + 1 < args.Length ? args[i + 1] : null;
    }

    private static string Exiger(string[] args, string nom) =>
        Option(args, nom) is { Length: > 0 } v ? v : throw new ArgumentException($"Option {nom} obligatoire.");
}
